package manager

import (
	"fmt"
	"hteam/modx-autoskh/internal/launcher"
	"hteam/modx-autoskh/internal/model"
	"hteam/modx-autoskh/internal/protocol"
	"hteam/modx-autoskh/internal/store"
	"strings"
	"time"
)

// --- Socket Handlers ---

// bindWindowAsync tìm cửa sổ Unity của PID vừa mở trong nền (tối đa 10s) để đặt tiêu đề mà không làm nghẽn luồng khởi chạy/supervisor.
func (m *Manager) bindWindowAsync(accountID string, pid int, defaultTitle string) {
	if pid <= 0 {
		return
	}
	deadline := time.Now().Add(10 * time.Second)
	for time.Now().Before(deadline) {
		select {
		case <-m.ctx.Done():
			return
		case <-time.After(150 * time.Millisecond):
		}
		m.mu.RLock()
		rt, ok := m.runtimes[accountID]
		stillSameProc := ok && rt.Running && rt.PID == pid && !rt.Headless
		alreadyBound := ok && rt.HWND != 0
		m.mu.RUnlock()
		if !stillSameProc || alreadyBound {
			return
		}
		hwnd := launcher.FindMainWindowByPID(pid)
		if hwnd != 0 {
			title := defaultTitle
			if acc, hasAcc := m.store.GetAccountByID(accountID); hasAcc {
				sv, _ := m.store.GetServerByID(acc.ServerID)
				cfg := m.store.GetSettings()
				title = m.windowTitleForAccount(acc, sv, cfg.PrivacyMode)
			}
			launcher.SetWindowTitle(hwnd, title)
			m.mu.Lock()
			if rt, ok := m.runtimes[accountID]; ok && rt.Running && rt.PID == pid {
				rt.HWND = hwnd
			}
			m.mu.Unlock()
			return
		}
	}
}

// validateHello chặn sớm tiến trình trùng (orphan/zombie) TRƯỚC KHI Hub ghi đè và đóng socket của tab chính đang sống.
func (m *Manager) validateHello(accountID, username string, pid int, sig string) bool {
	if accountID == "" {
		return false
	}
	acc, exists := m.store.GetAccountByID(accountID)
	if !exists || (username != "" && !strings.EqualFold(acc.Username, username)) {
		return false
	}
	m.mu.Lock()
	rt := m.getOrCreateRuntimeLocked(accountID)
	if rt.Running && rt.PID > 0 && pid > 0 && rt.PID != pid && !m.isSwarmPID(pid) && launcher.IsProcessAlive(rt.PID) {
		keepPID := rt.PID
		m.mu.Unlock()
		go launcher.KillProcess(pid)
		m.addLog("WARN", acc.Username, fmt.Sprintf("Đã chặn & dọn tiến trình trùng PID=%d (bảo toàn socket tab chính PID=%d)", pid, keepPID))
		return false
	}
	if m.stopping[accountID] && pid > 0 {
		m.mu.Unlock()
		if !m.isSwarmPID(pid) {
			go launcher.KillProcess(pid)
		}
		return false
	}
	m.mu.Unlock()
	return true
}

func (m *Manager) handleHello(accountID, username string, pid int, sig string) {
	acc, exists := m.store.GetAccountByID(accountID)
	if !exists || (username != "" && !strings.EqualFold(acc.Username, username)) {
		_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "exit"})
		m.hub.Disconnect(accountID)
		return
	}

	// Xác thực chữ ký đồng bộ chéo Go EXE <-> C# DLL (chống gắn DLL bị chỉnh sửa / rebrand)
	if !store.RuntimeIntegrityOK() || !strings.EqualFold(strings.TrimSpace(sig), store.ComputeSessionSig(accountID)) {
		reason := "Phát hiện file client bị chỉnh sửa chữ ký — dừng auto"
		m.mu.Lock()
		delete(m.desiredRunning, accountID)
		m.fatalErrors[accountID] = reason
		rt := m.getOrCreateRuntimeLocked(accountID)
		rt.FSMState = "ERROR"
		rt.LastError = reason
		rt.StatusText = reason
		m.mu.Unlock()
		_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "pause"})
		_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "exit"})
		m.hub.Disconnect(accountID)
		m.addLog("ERROR", acc.Username, reason)
		m.notifyUI()
		return
	}

	m.mu.Lock()
	rt := m.getOrCreateRuntimeLocked(accountID)
	// Chống tiến trình trùng (orphan/zombie) giành socket của tab chính đang sống
	if rt.Running && rt.PID > 0 && pid > 0 && rt.PID != pid && !m.isSwarmPID(pid) && launcher.IsProcessAlive(rt.PID) {
		keepPID := rt.PID
		m.mu.Unlock()
		m.hub.Disconnect(accountID)
		go launcher.KillProcess(pid)
		m.addLog("WARN", acc.Username, fmt.Sprintf("Đã dọn tiến trình trùng PID=%d (giữ tab chính PID=%d)", pid, keepPID))
		return
	}
	if m.stopping[accountID] && pid > 0 {
		m.mu.Unlock()
		m.hub.Disconnect(accountID)
		if !m.isSwarmPID(pid) {
			go launcher.KillProcess(pid)
		}
		return
	}
	wasConnected := rt.Connected
	rt.Connected = true
	rt.Running = true
	if pid > 0 {
		rt.PID = pid
		if !rt.Headless && rt.HWND == 0 {
			rt.HWND = launcher.FindMainWindowByPID(pid)
		}
	}
	rt.LastHeartbeat = model.NowUnixMs()
	if !wasConnected {
		appendAccHistoryLocked(rt, fmt.Sprintf("[SOCKET] Client PID=%d đã kết nối", pid))
	}
	m.mu.Unlock()

	// Đẩy mã xác nhận phiên + Profile & trạng thái Che TK mới nhất xuống client
	_ = m.hub.SendTo(accountID, protocol.ServerCmd{
		Cmd: "session_sync",
		Data: map[string]string{
			"ack": store.ComputeServerAck(accountID),
			"tag": store.HudHeaderLabel(),
		},
	})
	cfg := m.store.GetSettings()
	if prof, ok2 := m.store.GetProfileByID(acc.ProfileID); ok2 {
		_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "profile_update", Data: prof})
		m.pushAccountConfigToClient(acc, prof)
	}
	_ = m.hub.SendTo(accountID, protocol.ServerCmd{
		Cmd:  "set_privacy",
		Data: map[string]bool{"enabled": cfg.PrivacyMode},
	})
	sv, _ := m.store.GetServerByID(acc.ServerID)
	m.mu.RLock()
	var hwnd uintptr
	if rt, ok3 := m.runtimes[accountID]; ok3 {
		hwnd = rt.HWND
	}
	m.mu.RUnlock()
	if hwnd != 0 {
		launcher.SetWindowTitle(hwnd, m.windowTitleForAccount(acc, sv, cfg.PrivacyMode))
	}
	m.addLog("INFO", acc.Username, "Client đã kết nối Socket NDJSON")
	m.notifyUI()
}

func (m *Manager) accountDisplayAlias(accountID string) string {
	accs := m.store.GetAccounts()
	for i, a := range accs {
		if a.ID == accountID {
			return fmt.Sprintf("Acc #%d", i+1)
		}
	}
	return "Acc ***"
}

func (m *Manager) windowTitleForAccount(acc model.Account, sv model.ServerConfig, privacy bool) string {
	name := acc.Username
	if privacy {
		name = m.accountDisplayAlias(acc.ID)
	}
	return fmt.Sprintf("%s | %s | %s", store.WindowTitlePrefix(), name, sv.Name)
}

// SetPrivacyMode bật/tắt chế độ Che TK ngay lập tức trên tiêu đề mọi cửa sổ game và HUD trong game.
func (m *Manager) SetPrivacyMode(on bool) {
	accs := m.store.GetAccounts()
	accMap := make(map[string]model.Account, len(accs))
	aliasMap := make(map[string]string, len(accs))
	for i, a := range accs {
		accMap[a.ID] = a
		aliasMap[a.ID] = fmt.Sprintf("Acc #%d", i+1)
	}

	type targetWin struct {
		id   string
		hwnd uintptr
		pid  int
	}
	m.mu.RLock()
	targets := make([]targetWin, 0, len(m.runtimes))
	for id, rt := range m.runtimes {
		if rt.Running || rt.PID > 0 || m.hub.IsConnected(id) {
			h := rt.HWND
			p := rt.PID
			if rt.Headless {
				h = 0
				p = 0
			}
			targets = append(targets, targetWin{id: id, hwnd: h, pid: p})
		}
	}
	m.mu.RUnlock()

	for _, t := range targets {
		hwnd := t.hwnd
		if hwnd == 0 && t.pid > 0 {
			hwnd = launcher.FindMainWindowByPID(t.pid)
			if hwnd != 0 {
				m.mu.Lock()
				if rt, ok := m.runtimes[t.id]; ok {
					rt.HWND = hwnd
				}
				m.mu.Unlock()
			}
		}
		if acc, ok := accMap[t.id]; ok && hwnd != 0 {
			sv, _ := m.store.GetServerByID(acc.ServerID)
			name := acc.Username
			if on {
				name = aliasMap[t.id]
			}
			launcher.SetWindowTitle(hwnd, fmt.Sprintf("%s | %s | %s", store.WindowTitlePrefix(), name, sv.Name))
		}
		if m.hub.IsConnected(t.id) {
			_ = m.hub.SendTo(t.id, protocol.ServerCmd{
				Cmd:  "set_privacy",
				Data: map[string]bool{"enabled": on},
			})
		}
	}
	m.notifyUI()
}
