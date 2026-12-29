package manager

import (
	"context"
	"fmt"
	"hteam/modx-autoskh/internal/launcher"
	"hteam/modx-autoskh/internal/model"
	"hteam/modx-autoskh/internal/notify"
	"hteam/modx-autoskh/internal/protocol"
	"hteam/modx-autoskh/internal/store"
	"sync"
	"time"
)

const maxLogEntries = 500

// Manager là bộ não điều phối đa tab, vòng đời tiến trình, Proxy, Watchdog & Telegram.
type Manager struct {
	store    *store.Store
	hub      *protocol.Hub
	swarm    *launcher.SwarmDaemon
	telegram *notify.TelegramClient

	mu                 sync.RWMutex
	runtimes           map[string]*model.AccountRuntime
	desiredRunning     map[string]bool        // Giữ 24/7: mọi tab đã bấm Chạy tự mở lại khi tắt/lag/crash cho tới khi bấm Dừng!
	restartTimes       map[string][]time.Time // Circuit breaker: đếm số lần restart trong 10 phút
	fatalErrors        map[string]string      // Chặn auto-reopen khi sai mật khẩu / bị khóa acc
	knownLootCounts    map[string]map[string]int
	ramHighSince       map[string]time.Time // Mốc bắt đầu vượt ngưỡng RAM liên tục (chốt chặn 3 phút chống tắt oan)
	ramLastTrimAt      map[string]time.Time // Mốc gần nhất đã xả RAM nhẹ cho tab
	headlessLastTrimAt map[string]time.Time // Mốc gần nhất trim nhẹ WorkingSet cho tab Headless (mỗi 90s)
	launchModeOverride map[string]string    // Ghi đè tạm chế độ mở tab: "headless" | "visible" (giữ xuyên Watchdog tới khi bấm Dừng)
	launching          map[string]bool      // Khóa chống mở trùng 2 tiến trình cho cùng 1 acc (double-click / chuyển chế độ / Watchdog)
	stopping           map[string]bool      // Đánh dấu đang trong pha đóng tab cũ + chờ xả phiên (chặn tiến trình cũ nối lại)
	launchSeq          map[string]uint64    // Số thứ tự phiên mở tab (hủy ngay các đợt mở hàng loạt / timer trễ khi bấm Dừng)
	lastRamSampleAt    time.Time
	autoRunning        bool
	autoRunMode        string // "" (theo Profile) | "visible" | "headless"
	inMaintenance      bool
	outsideSchedule    bool
	maintReason        string
	dynamicMaintActive bool
	dynamicMaintUntil  time.Time
	lastMaintProbeAt   time.Time
	nextLaunchAt       time.Time
	logs               []model.LogEntry
	onStateChanged     func()

	ctx    context.Context
	cancel context.CancelFunc
}

func New(st *store.Store, onStateChanged func()) *Manager {
	ctx, cancel := context.WithCancel(context.Background())
	m := &Manager{
		store:              st,
		telegram:           notify.NewTelegramClient(),
		runtimes:           make(map[string]*model.AccountRuntime),
		desiredRunning:     make(map[string]bool),
		restartTimes:       make(map[string][]time.Time),
		fatalErrors:        make(map[string]string),
		knownLootCounts:    make(map[string]map[string]int),
		ramHighSince:       make(map[string]time.Time),
		ramLastTrimAt:      make(map[string]time.Time),
		headlessLastTrimAt: make(map[string]time.Time),
		launchModeOverride: make(map[string]string),
		launching:          make(map[string]bool),
		stopping:           make(map[string]bool),
		launchSeq:          make(map[string]uint64),
		logs:               make([]model.LogEntry, 0, maxLogEntries),
		onStateChanged:     onStateChanged,
		ctx:                ctx,
		cancel:             cancel,
	}

	m.swarm = launcher.NewSwarmDaemon(m.handleSwarmAccountExit)

	cfg := st.GetSettings()
	m.hub = protocol.NewHub(cfg.SocketPort, protocol.Handlers{
		ValidateHello: m.validateHello,
		OnHello:       m.handleHello,
		OnTelemetry:   m.handleTelemetry,
		OnEvent:       m.handleEvent,
		OnCaptcha:     m.handleCaptcha,
		OnDisconnect:  m.handleDisconnect,
	})
	return m
}

func (m *Manager) Start() error {
	if err := m.hub.Start(m.ctx); err != nil {
		m.addLog("ERROR", "SYSTEM", err.Error())
		return err
	}
	cfg := m.store.GetSettings()
	m.addLog("INFO", "SYSTEM", fmt.Sprintf("Socket NDJSON sẵn sàng tại 127.0.0.1:%d", cfg.SocketPort))
	go m.supervisorLoop()
	return nil
}

func (m *Manager) Stop() {
	m.SetAutoRunning(false)
	m.StopAllTabs()
	if m.swarm != nil {
		m.swarm.Shutdown()
	}
	m.cancel()
	m.hub.Close()
}

func (m *Manager) SetAutoRunning(on bool) {
	m.SetAutoRunningWithMode(on, "")
}

func (m *Manager) SetAutoRunningWithMode(on bool, mode string) {
	normMode := ""
	switch mode {
	case "visible", "headless":
		normMode = mode
	}
	m.mu.Lock()
	m.autoRunning = on
	if on {
		m.autoRunMode = normMode
	} else {
		m.autoRunMode = ""
	}
	m.nextLaunchAt = time.Time{}
	m.mu.Unlock()
	if on {
		if normMode == "headless" {
			m.addLog("INFO", "SYSTEM", "Bật Auto Xoay Vòng — Chế độ 👻 Ẩn tab (Rust IOCP)")
		} else if normMode == "visible" {
			m.addLog("INFO", "SYSTEM", "Bật Auto Xoay Vòng — Chế độ 👁 Hiện tab (Rust 30 FPS · Win2012+)")
		} else {
			m.addLog("INFO", "SYSTEM", "Bật chế độ tự động quản lý & xoay vòng dàn acc")
		}
	} else {
		m.addLog("INFO", "SYSTEM", "Tạm dừng tự động mở thêm tab")
	}
	m.notifyUI()
}

func (m *Manager) AutoRunMode() string {
	m.mu.RLock()
	defer m.mu.RUnlock()
	return m.autoRunMode
}

func (m *Manager) isSwarmPID(pid int) bool {
	if m.swarm == nil || pid <= 0 {
		return false
	}
	spid := m.swarm.PID()
	return spid > 0 && spid == pid
}

func (m *Manager) isAccountAliveLocked(accountID string, rt *model.AccountRuntime) bool {
	if rt == nil || !rt.Running {
		return false
	}
	if m.swarm != nil && m.swarm.IsAccountActive(accountID) {
		return true
	}
	if m.isSwarmPID(rt.PID) {
		return false
	}
	return rt.PID > 0 && launcher.IsProcessAlive(rt.PID)
}

func (m *Manager) handleSwarmAccountExit(accountID, reason string) {
	m.mu.Lock()
	if rt, ok := m.runtimes[accountID]; ok && rt != nil && (m.isSwarmPID(rt.PID) || rt.Headless) {
		rt.Running = false
		rt.Connected = false
		rt.PID = 0
		rt.HWND = 0
		rt.RamMB = 0
		rt.SwarmTotalKB = 0
		if rt.FSMState != "DONE" && rt.FSMState != "ERROR" {
			rt.FSMState = "IDLE"
			rt.StatusText = "Phiên ẩn tab kết thúc (" + reason + ")"
		}
	}
	m.mu.Unlock()
	m.notifyUI()
}

func (m *Manager) IsAutoRunning() bool {
	m.mu.RLock()
	defer m.mu.RUnlock()
	return m.autoRunning
}

// StartAccounts mở 1 hoặc nhiều tài khoản được chọn (giãn nhịp jitter trong goroutine, theo mặc định Profile).
func (m *Manager) StartAccounts(ids []string) {
	if len(ids) == 0 {
		return
	}
	seqs := make(map[string]uint64, len(ids))
	m.mu.Lock()
	if m.dynamicMaintActive {
		m.dynamicMaintActive = false
		m.inMaintenance = false
		m.maintReason = ""
	}
	for _, id := range ids {
		delete(m.launchModeOverride, id)
		m.launchSeq[id]++
		seqs[id] = m.launchSeq[id]
	}
	m.mu.Unlock()
	go func() {
		cfg := m.store.GetSettings()
		anyVisible := false
		for i, id := range ids {
			m.mu.RLock()
			canceled := m.launchSeq[id] != seqs[id] || m.inMaintenance || m.outsideSchedule
			m.mu.RUnlock()
			if canceled {
				continue
			}
			if err := m.StartOne(id); err != nil {
				m.addLog("ERROR", id, err.Error())
			} else {
				m.mu.RLock()
				if rt, ok := m.runtimes[id]; ok && !rt.Headless {
					anyVisible = true
				}
				m.mu.RUnlock()
			}
			if i < len(ids)-1 {
				delay := randomDelayMs(cfg.LoginDelayMinMs, cfg.LoginDelayMaxMs)
				select {
				case <-time.After(delay):
				case <-m.ctx.Done():
					return
				}
			}
		}
		if anyVisible && cfg.AutoArrangeGrid {
			time.Sleep(800 * time.Millisecond)
			m.ArrangeAllWindows()
		}
	}()
}

// StartHeadless mở (hoặc chuyển từ có hình sang) 1 hoặc nhiều tài khoản ở chế độ TREO NGẦM KHÔNG CỬA SỔ (Headless VPS).
func (m *Manager) StartHeadless(ids []string) {
	if len(ids) == 0 {
		return
	}
	seqs := make(map[string]uint64, len(ids))
	m.mu.Lock()
	if m.dynamicMaintActive {
		m.dynamicMaintActive = false
		m.inMaintenance = false
		m.maintReason = ""
	}
	for _, id := range ids {
		m.launchSeq[id]++
		seqs[id] = m.launchSeq[id]
	}
	m.mu.Unlock()
	go func() {
		cfg := m.store.GetSettings()
		for i, id := range ids {
			m.mu.Lock()
			if m.launchSeq[id] != seqs[id] || m.launching[id] || m.inMaintenance || m.outsideSchedule {
				m.mu.Unlock()
				continue
			}
			m.launching[id] = true
			m.launchModeOverride[id] = "headless"
			rt, ok := m.runtimes[id]
			wasVisibleRunning := ok && rt.Running && !rt.Headless
			if wasVisibleRunning {
				// Tạm tắt desiredRunning trong lúc đổi chế độ để Watchdog không đua mở song song
				delete(m.desiredRunning, id)
				m.stopping[id] = true
			}
			m.mu.Unlock()

			func() {
				defer func() {
					m.mu.Lock()
					delete(m.launching, id)
					delete(m.stopping, id)
					m.mu.Unlock()
				}()
				if wasVisibleRunning {
					m.stopOneWithSeq(id, "Đang chuyển sang treo ngầm Headless...", true, false)
					m.mu.Lock()
					delete(m.desiredRunning, id)
					m.mu.Unlock()
					// Chờ 2.5s để server NRO xả hẳn phiên đăng nhập cũ (tránh văng "đang đăng nhập ở máy khác")
					select {
					case <-time.After(2500 * time.Millisecond):
					case <-m.ctx.Done():
						return
					}
					m.mu.Lock()
					delete(m.stopping, id)
					canceled := m.launchSeq[id] != seqs[id]
					m.mu.Unlock()
					if canceled {
						return
					}
				}
				m.ResetCircuitBreaker([]string{id})
				if err := m.startOneInternal(id, true); err != nil {
					m.addLog("ERROR", id, err.Error())
				}
			}()
			if i < len(ids)-1 {
				delay := randomDelayMs(cfg.LoginDelayMinMs, cfg.LoginDelayMaxMs)
				select {
				case <-time.After(delay):
				case <-m.ctx.Done():
					return
				}
			}
		}
	}()
}

// StartVisible mở (hoặc khởi động lại từ Headless) 1 hoặc nhiều tài khoản ở chế độ CÓ CỬA SỔ để người dùng cầm tay.
func (m *Manager) StartVisible(ids []string) {
	if len(ids) == 0 {
		return
	}
	seqs := make(map[string]uint64, len(ids))
	m.mu.Lock()
	if m.dynamicMaintActive {
		m.dynamicMaintActive = false
		m.inMaintenance = false
		m.maintReason = ""
	}
	for _, id := range ids {
		m.launchSeq[id]++
		seqs[id] = m.launchSeq[id]
	}
	m.mu.Unlock()
	go func() {
		cfg := m.store.GetSettings()
		anyStarted := false
		for i, id := range ids {
			m.mu.Lock()
			if m.launchSeq[id] != seqs[id] || m.launching[id] || m.inMaintenance || m.outsideSchedule {
				m.mu.Unlock()
				continue
			}
			m.launching[id] = true
			m.launchModeOverride[id] = "visible"
			rt, ok := m.runtimes[id]
			wasHeadlessRunning := ok && rt.Running && rt.Headless
			if wasHeadlessRunning {
				// Tạm tắt desiredRunning trong lúc đổi chế độ để Watchdog không đua mở song song
				delete(m.desiredRunning, id)
				m.stopping[id] = true
			}
			m.mu.Unlock()

			func() {
				defer func() {
					m.mu.Lock()
					delete(m.launching, id)
					delete(m.stopping, id)
					m.mu.Unlock()
				}()
				if wasHeadlessRunning {
					m.stopOneWithSeq(id, "Đang chuyển sang chế độ có hình...", true, false)
					m.mu.Lock()
					delete(m.desiredRunning, id)
					m.mu.Unlock()
					// Chờ 2.5s để server NRO xả hẳn phiên đăng nhập cũ (tránh văng "đang đăng nhập ở máy khác")
					select {
					case <-time.After(2500 * time.Millisecond):
					case <-m.ctx.Done():
						return
					}
					m.mu.Lock()
					delete(m.stopping, id)
					canceled := m.launchSeq[id] != seqs[id]
					m.mu.Unlock()
					if canceled {
						return
					}
				}
				m.ResetCircuitBreaker([]string{id})
				if err := m.startOneInternal(id, true); err != nil {
					m.addLog("ERROR", id, err.Error())
				} else {
					anyStarted = true
				}
			}()
			if i < len(ids)-1 {
				delay := randomDelayMs(cfg.LoginDelayMinMs, cfg.LoginDelayMaxMs)
				select {
				case <-time.After(delay):
				case <-m.ctx.Done():
					return
				}
			}
		}
		if anyStarted && cfg.AutoArrangeGrid {
			time.Sleep(800 * time.Millisecond)
			m.ArrangeAllWindows()
		}
	}()
}

// StartOne khởi chạy 1 tab tài khoản cụ thể.
func (m *Manager) StartOne(accountID string) error {
	return m.startOneInternal(accountID, false)
}

func (m *Manager) startOneInternal(accountID string, alreadyLockedLaunch bool) error {
	if !store.RuntimeIntegrityOK() {
		return fmt.Errorf("phát hiện bản cài đặt đã bị chỉnh sửa — dừng khởi chạy")
	}
	acc, ok := m.store.GetAccountByID(accountID)
	if !ok {
		return fmt.Errorf("không tìm thấy tài khoản %s", accountID)
	}
	m.mu.Lock()
	if !alreadyLockedLaunch {
		if m.launching[accountID] {
			m.mu.Unlock()
			return nil
		}
		m.launching[accountID] = true
		defer func() {
			m.mu.Lock()
			delete(m.launching, accountID)
			m.mu.Unlock()
		}()
	}
	rt := m.getOrCreateRuntimeLocked(accountID)
	if m.isAccountAliveLocked(accountID, rt) {
		m.mu.Unlock()
		return nil
	}
	delete(m.stopping, accountID)
	expectSeq := m.launchSeq[accountID]
	modeOverride := m.launchModeOverride[accountID]
	if modeOverride == "" && m.autoRunning && m.autoRunMode != "" {
		modeOverride = m.autoRunMode
	}
	m.mu.Unlock()

	cfg := m.store.GetSettings()
	sv, _ := m.store.GetServerByID(acc.ServerID)
	prof, _ := m.store.GetProfileByID(acc.ProfileID)
	headless := prof.HeadlessMode
	if modeOverride == "headless" {
		headless = true
	} else if modeOverride == "visible" {
		headless = false
	}

	proxyStr, proxyType, proxyLabel := m.resolveProxyForAccount(acc, cfg)

	launchSpec := launcher.LaunchSpec{
		GameExePath:  cfg.GameExePath,
		RuntimeDir:   m.store.RuntimeDir(),
		Account:      acc,
		Server:       sv,
		Profile:      prof,
		ProxyStr:     proxyStr,
		ProxyType:    proxyType,
		SocketPort:   cfg.SocketPort,
		WindowWidth:  cfg.WindowWidth,
		WindowHeight: cfg.WindowHeight,
		Headless:     headless,
		PrivacyMode:  cfg.PrivacyMode,
		DisplayAlias: m.accountDisplayAlias(acc.ID),
		TitlePrefix:  store.WindowTitlePrefix(),
	}

	var res launcher.LaunchResult
	var err error
	usedSwarm := false
	if headless && m.swarm != nil && launcher.IsSwarmAvailable(cfg.GameExePath) {
		var spid int
		spid, err = m.swarm.StartAccount(launchSpec)
		if err == nil {
			res = launcher.LaunchResult{PID: spid, HWND: 0, Title: "nro-swarm"}
			usedSwarm = true
		} else {
			m.addLog("WARN", acc.Username, fmt.Sprintf("Swarm IOCP fallback sang nro-client.exe: %v", err))
		}
	}
	if !usedSwarm {
		res, err = launcher.StartGame(launchSpec)
	}
	if err != nil {
		m.mu.Lock()
		rt := m.getOrCreateRuntimeLocked(accountID)
		rt.LastError = err.Error()
		rt.FSMState = "ERROR"
		rt.StatusText = err.Error()
		m.mu.Unlock()
		m.notifyUI()
		return err
	}

	now := model.NowUnixMs()
	m.mu.Lock()
	if m.launchSeq[accountID] != expectSeq || m.ctx.Err() != nil {
		m.mu.Unlock()
		if usedSwarm && m.swarm != nil {
			m.swarm.StopAccount(accountID)
		} else {
			_ = launcher.KillProcess(res.PID)
		}
		return nil
	}
	delete(m.fatalErrors, accountID)
	m.desiredRunning[accountID] = true
	rt = m.getOrCreateRuntimeLocked(accountID)
	alreadyConnected := rt.Connected && rt.PID == res.PID
	rt.Running = true
	if !alreadyConnected {
		rt.Connected = false
	}
	rt.Headless = headless
	rt.PID = res.PID
	if res.HWND != 0 {
		rt.HWND = res.HWND
	} else if !alreadyConnected {
		rt.HWND = 0
	}
	rt.ActiveProxy = proxyLabel
	rt.StartedAt = now
	rt.LastHeartbeat = now
	if !alreadyConnected {
		// Xóa sạch trạng thái phiên cũ để QLTK không bao giờ hiển thị nhầm Map/Khu/Túi cũ khi tab mới đang đăng nhập
		rt.CharName = ""
		rt.MapID = 0
		rt.MapName = ""
		rt.ZoneID = 0
		rt.ZonePlayers = 0
		rt.ZoneMax = 0
		rt.CX = 0
		rt.CY = 0
		rt.InPrivateMap = false
		rt.TicketRemain = ""
		rt.LastExpSec = -1
		rt.HitsPerMin = 0
		rt.TotalHits = 0
		rt.TargetMob = ""
		rt.ActiveSkill = ""
		rt.HP = 0
		rt.HPMax = 0
		rt.MP = 0
		rt.MPMax = 0
		rt.BagUsed = 0
		rt.BagMax = 0
		rt.BoxUsed = 0
		rt.BoxMax = 0
		rt.RamMB = 0
		rt.FSMState = "LOGIN"
		if headless {
			rt.StatusText = "👻 Đang khởi động ngầm & đăng nhập..."
		} else {
			rt.StatusText = "Đang khởi động & đăng nhập..."
		}
	}
	rt.LastError = ""
	if headless {
		appendAccHistoryLocked(rt, "[SYSTEM] Mở tab 👻 Treo ngầm Headless ("+sv.Name+" · "+prof.Name+")")
	} else {
		appendAccHistoryLocked(rt, "[SYSTEM] Mở tab 👁 Có cửa sổ ("+sv.Name+" · "+prof.Name+")")
	}
	delete(m.headlessLastTrimAt, accountID)
	needBindWin := !headless && rt.HWND == 0
	m.mu.Unlock()

	if needBindWin {
		go m.bindWindowAsync(accountID, res.PID, res.Title)
	}

	modeTag := ""
	if headless {
		modeTag = " · 👻 Headless"
	}
	m.addLog("INFO", acc.Username, fmt.Sprintf("Mở tab PID=%d (%s · %s%s · Proxy: %s)", res.PID, sv.Name, prof.Name, modeTag, proxyLabel))
	m.notifyUI()
	return nil
}
