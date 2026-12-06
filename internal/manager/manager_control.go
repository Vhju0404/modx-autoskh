package manager

import (
	"encoding/json"
	"fmt"
	"hteam/modx-autoskh/internal/launcher"
	"hteam/modx-autoskh/internal/model"
	"hteam/modx-autoskh/internal/protocol"
	"os"
	"strings"
	"sync"
	"time"
)

// StopAccounts tắt 1 danh sách tài khoản theo yêu cầu người dùng (hủy tự mở lại 24/7, chạy song song siêu nhanh).
func (m *Manager) StopAccounts(ids []string) {
	if len(ids) == 0 {
		return
	}
	if len(ids) == 1 {
		m.stopOneInternal(ids[0], "Người dùng dừng", false)
		return
	}
	sem := make(chan struct{}, 32)
	var wg sync.WaitGroup
	for _, id := range ids {
		accID := id
		wg.Add(1)
		go func() {
			defer wg.Done()
			sem <- struct{}{}
			defer func() { <-sem }()
			m.stopOneNoNotify(accID, "Người dùng dừng", false)
		}()
	}
	wg.Wait()
	m.notifyUI()
}

// RestartAccounts khởi động lại 1 hoặc nhiều tài khoản nhưng GIỮ NGUYÊN chế độ hiện tại (👻 Headless hoặc 👁 Có cửa sổ).
func (m *Manager) RestartAccounts(ids []string) {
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
		anyVisible := false
		for i, id := range ids {
			m.mu.Lock()
			if m.launchSeq[id] != seqs[id] || m.launching[id] || m.inMaintenance || m.outsideSchedule {
				m.mu.Unlock()
				continue
			}
			m.launching[id] = true
			savedMode := m.launchModeOverride[id]
			if savedMode == "" {
				if rt, ok := m.runtimes[id]; ok && rt.Running {
					if rt.Headless {
						savedMode = "headless"
					} else {
						savedMode = "visible"
					}
				}
			}
			wasRunning := false
			if rt, ok := m.runtimes[id]; ok && (rt.Running || rt.PID > 0) {
				wasRunning = true
				m.stopping[id] = true
			}
			delete(m.desiredRunning, id)
			m.mu.Unlock()

			func() {
				defer func() {
					m.mu.Lock()
					delete(m.launching, id)
					delete(m.stopping, id)
					m.mu.Unlock()
				}()
				if wasRunning {
					m.stopOneWithSeq(id, "Đang khởi động lại tab...", false, false)
					select {
					case <-time.After(1500 * time.Millisecond):
					case <-m.ctx.Done():
						return
					}
				}
				m.mu.Lock()
				delete(m.stopping, id)
				if m.launchSeq[id] != seqs[id] {
					m.mu.Unlock()
					return
				}
				if savedMode != "" {
					m.launchModeOverride[id] = savedMode
				}
				m.mu.Unlock()
				m.ResetCircuitBreaker([]string{id})
				if err := m.startOneInternal(id, true); err != nil {
					m.addLog("ERROR", id, err.Error())
				} else if savedMode != "headless" {
					anyVisible = true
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
		if anyVisible && cfg.AutoArrangeGrid {
			time.Sleep(800 * time.Millisecond)
			m.ArrangeAllWindows()
		}
	}()
}

// PurgeAccounts dừng tab, ngắt socket và xóa sạch mọi state RAM + file runtime của acc bị xóa.
func (m *Manager) PurgeAccounts(ids []string) {
	for _, id := range ids {
		m.stopOneInternal(id, "Đã xóa tài khoản", false)
		m.hub.Disconnect(id)
		_ = os.Remove(m.store.RuntimeProfilePath(id))
	}
	m.mu.Lock()
	for _, id := range ids {
		delete(m.runtimes, id)
		delete(m.desiredRunning, id)
		delete(m.restartTimes, id)
		delete(m.fatalErrors, id)
		delete(m.knownLootCounts, id)
		delete(m.ramHighSince, id)
		delete(m.ramLastTrimAt, id)
		delete(m.headlessLastTrimAt, id)
		delete(m.launchModeOverride, id)
		delete(m.launching, id)
		delete(m.stopping, id)
		delete(m.launchSeq, id)
	}
	m.mu.Unlock()
	m.notifyUI()
}

// SyncAccountUpdated đồng bộ sạch state runtime / profile / socket khi người dùng sửa tài khoản.
func (m *Manager) SyncAccountUpdated(oldAcc, newAcc model.Account) {
	identityChanged := !strings.EqualFold(oldAcc.Username, newAcc.Username) || oldAcc.ServerID != newAcc.ServerID
	if identityChanged {
		// Đổi sang tài khoản hoặc server khác -> dừng tab cũ & xóa sạch runtime/loot cũ để không lẫn data
		m.stopOneInternal(newAcc.ID, "Đã cập nhật tài khoản mới", false)
		m.hub.Disconnect(newAcc.ID)
		m.mu.Lock()
		delete(m.runtimes, newAcc.ID)
		delete(m.desiredRunning, newAcc.ID)
		delete(m.restartTimes, newAcc.ID)
		delete(m.fatalErrors, newAcc.ID)
		delete(m.knownLootCounts, newAcc.ID)
		delete(m.ramHighSince, newAcc.ID)
		delete(m.ramLastTrimAt, newAcc.ID)
		delete(m.headlessLastTrimAt, newAcc.ID)
		delete(m.launchModeOverride, newAcc.ID)
		m.mu.Unlock()
		_ = m.store.DeleteLootHistoryByAccounts([]string{newAcc.ID})
	} else {
		// Giữ nguyên acc -> xóa lỗi cũ (nếu vừa đổi pass/proxy) & đẩy profile mới xuống tab đang chạy
		m.ResetCircuitBreaker([]string{newAcc.ID})
	}

	if prof, ok := m.store.GetProfileByID(newAcc.ProfileID); ok {
		pFile := m.store.RuntimeProfilePath(newAcc.ID)
		if b, err := json.Marshal(prof); err == nil {
			_ = os.WriteFile(pFile, b, 0o600)
		}
		if !identityChanged && m.hub.IsConnected(newAcc.ID) {
			_ = m.hub.SendTo(newAcc.ID, protocol.ServerCmd{
				Cmd:  "profile_update",
				Data: prof,
			})
			m.pushAccountConfigToClient(newAcc, prof)
		}
	}
	m.notifyUI()
}

func (m *Manager) pushAccountConfigToClient(acc model.Account, prof model.FarmProfile) {
	if !m.hub.IsConnected(acc.ID) {
		return
	}
	cfg := m.store.GetSettings()
	zoneMode := acc.ZoneMode
	if zoneMode == "" || zoneMode == "profile" {
		zoneMode = prof.ZoneStrategy
	}
	zoneID := acc.ZoneID
	if acc.ZoneMode == "" || acc.ZoneMode == "profile" {
		zoneID = prof.FixedZoneID
	}
	proxyStr, proxyType, proxyLabel := m.resolveProxyForAccount(acc, cfg)
	m.mu.Lock()
	if rt, ok := m.runtimes[acc.ID]; ok {
		rt.ActiveProxy = proxyLabel
	}
	m.mu.Unlock()
	_ = m.hub.SendTo(acc.ID, protocol.ServerCmd{
		Cmd: "account_update",
		Data: map[string]interface{}{
			"map_id":     acc.MapID,
			"zone_mode":  zoneMode,
			"zone_id":    zoneID,
			"coord_x":    acc.CoordX,
			"coord_y":    acc.CoordY,
			"proxy":      proxyStr,
			"proxy_type": proxyType,
		},
	})
}

func (m *Manager) StopOne(accountID string, reason string) {
	m.stopOneInternal(accountID, reason, false)
}

func (m *Manager) stopOneInternal(accountID string, reason string, keepDesired bool) {
	m.stopOneNoNotify(accountID, reason, keepDesired)
	m.notifyUI()
}

func (m *Manager) stopOneWithSeq(accountID string, reason string, keepDesired bool, bumpSeq bool) {
	m.stopOneCore(accountID, reason, keepDesired, bumpSeq)
	m.notifyUI()
}

func (m *Manager) stopOneNoNotify(accountID string, reason string, keepDesired bool) {
	m.stopOneCore(accountID, reason, keepDesired, true)
}

func (m *Manager) stopOneCore(accountID string, reason string, keepDesired bool, bumpSeq bool) {
	m.mu.Lock()
	if bumpSeq {
		m.launchSeq[accountID]++
	}
	if !keepDesired {
		delete(m.desiredRunning, accountID)
		delete(m.launchModeOverride, accountID)
	}
	delete(m.headlessLastTrimAt, accountID)
	rt, ok := m.runtimes[accountID]
	var pid int
	if ok {
		pid = rt.PID
		rt.Running = false
		rt.Connected = false
		rt.Headless = false
		rt.PID = 0
		rt.HWND = 0
		if rt.FSMState != "DONE" && rt.FSMState != "ERROR" {
			rt.FSMState = "IDLE"
			rt.StatusText = reason
		}
	}
	m.mu.Unlock()

	isSwarm := (m.swarm != nil && m.swarm.IsAccountActive(accountID)) || m.isSwarmPID(pid)
	if isSwarm {
		if m.swarm != nil {
			m.swarm.StopAccount(accountID)
		}
		if m.hub.IsConnected(accountID) {
			_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "exit"})
			m.hub.Disconnect(accountID)
		}
	} else {
		if m.hub.IsConnected(accountID) {
			_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "exit"})
			// Chờ tối đa 700ms để client kịp đóng TCP sạch với server Teamobi trước khi ép KillProcess
			for waited := 0; waited < 700 && pid > 0 && launcher.IsProcessAlive(pid); waited += 50 {
				time.Sleep(50 * time.Millisecond)
			}
		}
		if pid > 0 && launcher.IsProcessAlive(pid) {
			_ = launcher.KillProcess(pid)
		}
	}
	if acc, ok := m.store.GetAccountByID(accountID); ok && pid > 0 {
		m.addLog("INFO", acc.Username, fmt.Sprintf("Đã đóng tab (%s)", reason))
	}
}

func (m *Manager) StopAllTabs() {
	m.stopAllTabsInternal("Đóng toàn bộ tab", false)
}

func (m *Manager) stopAllTabsInternal(reason string, keepDesired bool) {
	accs := m.store.GetAccounts()
	m.mu.Lock()
	for _, a := range accs {
		m.launchSeq[a.ID]++
	}
	ids := make([]string, 0, len(m.runtimes))
	for id, rt := range m.runtimes {
		m.launchSeq[id]++
		if rt.Running || rt.PID > 0 {
			ids = append(ids, id)
		}
	}
	if !keepDesired {
		m.desiredRunning = make(map[string]bool)
		m.launchModeOverride = make(map[string]string)
	}
	m.mu.Unlock()
	if len(ids) == 0 {
		return
	}
	// Đóng song song toàn bộ tab (30 tab hoàn tất trong <= 700ms thay vì nối đuôi 21 giây!)
	sem := make(chan struct{}, 32)
	var wg sync.WaitGroup
	for _, id := range ids {
		accID := id
		wg.Add(1)
		go func() {
			defer wg.Done()
			sem <- struct{}{}
			defer func() { <-sem }()
			m.stopOneNoNotify(accID, reason, keepDesired)
		}()
	}
	wg.Wait()
	m.notifyUI()
}

// SendHotCommand gửi lệnh nóng trực tiếp qua Socket không cần tắt game.
func (m *Manager) SendHotCommand(ids []string, cmd string, data interface{}) int {
	sent := 0
	for _, id := range ids {
		if err := m.hub.SendTo(id, protocol.ServerCmd{Cmd: cmd, Data: data}); err == nil {
			sent++
			if acc, ok := m.store.GetAccountByID(id); ok {
				m.addLog("INFO", acc.Username, fmt.Sprintf("Gửi lệnh nóng: %s", cmd))
			}
		}
	}
	return sent
}

// PushProfileUpdate đẩy cấu hình FarmProfile mới xuống mọi tab đang dùng Profile đó ngay lập tức.
func (m *Manager) PushProfileUpdate(prof model.FarmProfile) {
	accs := m.store.GetAccounts()
	for _, acc := range accs {
		if acc.ProfileID == prof.ID {
			// Cập nhật luôn file runtime để lần restart sau ăn ngay
			pFile := m.store.RuntimeProfilePath(acc.ID)
			if b, err := json.Marshal(prof); err == nil {
				_ = os.WriteFile(pFile, b, 0o600)
			}
			if m.hub.IsConnected(acc.ID) {
				_ = m.hub.SendTo(acc.ID, protocol.ServerCmd{
					Cmd:  "profile_update",
					Data: prof,
				})
			}
		}
	}
	m.addLog("INFO", "SYSTEM", fmt.Sprintf("Đã đồng bộ live Profile '%s' xuống các tab đang chạy", prof.Name))
}

func (m *Manager) FocusAccountWindow(accountID string) {
	m.mu.RLock()
	rt, ok := m.runtimes[accountID]
	var hwnd uintptr
	var pid int
	if ok {
		hwnd = rt.HWND
		pid = rt.PID
	}
	m.mu.RUnlock()

	if hwnd == 0 && pid > 0 {
		hwnd = launcher.FindMainWindowByPID(pid)
	}
	if hwnd != 0 {
		launcher.FocusWindow(hwnd)
	}
}

func (m *Manager) ArrangeAllWindows() {
	cfg := m.store.GetSettings()
	type winEntry struct {
		id   string
		pid  int
		hwnd uintptr
	}
	m.mu.RLock()
	entries := make([]winEntry, 0, len(m.runtimes))
	for id, rt := range m.runtimes {
		if rt.Running && !rt.Headless && rt.PID > 0 {
			entries = append(entries, winEntry{id: id, pid: rt.PID, hwnd: rt.HWND})
		}
	}
	m.mu.RUnlock()

	hwnds := make([]uintptr, 0, len(entries))
	resolved := make(map[string]uintptr)
	for _, e := range entries {
		h := e.hwnd
		if h == 0 {
			h = launcher.FindMainWindowByPID(e.pid)
			if h != 0 {
				resolved[e.id] = h
			}
		}
		if h != 0 {
			hwnds = append(hwnds, h)
		}
	}
	if len(resolved) > 0 {
		m.mu.Lock()
		for id, h := range resolved {
			if rt, ok := m.runtimes[id]; ok {
				rt.HWND = h
			}
		}
		m.mu.Unlock()
	}
	launcher.ArrangeGrid(hwnds, cfg.WindowWidth, cfg.WindowHeight)
}
