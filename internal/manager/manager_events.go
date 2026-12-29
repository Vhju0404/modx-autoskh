package manager

import (
	"fmt"
	"hteam/modx-autoskh/internal/launcher"
	"hteam/modx-autoskh/internal/loot"
	"hteam/modx-autoskh/internal/model"
	"hteam/modx-autoskh/internal/protocol"
	"hteam/modx-autoskh/internal/store"
	"html"
	"strings"
	"time"
)

func (m *Manager) handleTelemetry(accountID string, t protocol.TelemetryPayload) {
	if _, exists := m.store.GetAccountByID(accountID); !exists {
		_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "exit"})
		m.hub.Disconnect(accountID)
		return
	}
	normLoot := loot.NormalizeItems(t.Loot)
	skhCount := 0
	starCount := 0
	for _, it := range normLoot {
		if it.IsSKH {
			skhCount++
		} else if it.Stars > 0 {
			starCount++
		}
	}

	planet := "TĐ"
	switch t.Gender {
	case 1:
		planet = "NM"
	case 2:
		planet = "XD"
	}

	var newSKH []model.LootItem
	m.mu.Lock()
	rt := m.getOrCreateRuntimeLocked(accountID)
	prevState := rt.FSMState
	prevStatus := rt.StatusText
	prevMap := rt.MapName
	prevPriv := rt.InPrivateMap
	rt.Connected = true
	rt.Running = true
	rt.CharName = t.CharName
	rt.Gender = t.Gender
	rt.Planet = planet
	rt.MapID = t.MapID
	rt.MapName = t.MapName
	rt.ZoneID = t.ZoneID
	rt.ZonePlayers = t.ZonePlayers
	rt.ZoneMax = t.ZoneMax
	rt.CX = t.CX
	rt.CY = t.CY
	rt.InPrivateMap = t.InPrivateMap
	rt.TicketRemain = t.TicketRemain
	rt.LastExpSec = t.LastExpSec
	rt.HitsPerMin = t.HitsPerMin
	rt.TotalHits = t.TotalHits
	rt.TargetMob = t.TargetMob
	rt.ActiveSkill = t.ActiveSkill
	rt.HP = t.HP
	rt.HPMax = t.HPMax
	rt.MP = t.MP
	rt.MPMax = t.MPMax
	// Chan telemetry pre-world (bag_max=0 & box_max=0) xoa trang chi so da nap truoc do.
	hasWorldStats := t.BagMax > 0 || t.BoxMax > 0 || t.LootReady
	if hasWorldStats || rt.Power == 0 {
		rt.Power = t.Power
		rt.Gold = t.Gold
		rt.Gem = t.Gem
		rt.GemLock = t.GemLock
		rt.TDLTMinutes = t.TDLTMinutes
		rt.HasTDLTActive = t.HasTDLTActive
		rt.HasLuckyGrass = t.HasLuckyGrass
		rt.IsNewMember = t.IsNewMember
		rt.MamRemain = t.MamRemain
		rt.LuckPercent = t.LuckPercent
		rt.LuckDetail = t.LuckDetail
		rt.TitleName = t.TitleName
		rt.TitleRemain = t.TitleRemain
		rt.TitleExpiryMs = t.TitleExpiryMs
		rt.BagUsed = t.BagUsed
		rt.BagMax = t.BagMax
		rt.BoxUsed = t.BoxUsed
		rt.BoxMax = t.BoxMax
	}
	rt.FSMState = t.FSMState
	rt.StatusText = t.StatusText
	rt.Paused = t.Paused
	rt.BlackScreen = t.BlackScreen
	if t.ActiveProxy != "" {
		rt.ActiveProxy = t.ActiveProxy
	}
	rt.LastHeartbeat = model.NowUnixMs()
	if prevState != t.FSMState || prevStatus != t.StatusText || prevMap != t.MapName || prevPriv != t.InPrivateMap {
		locTag := t.MapName
		if t.InPrivateMap {
			locTag += " (Map Riêng)"
		} else if t.MapName != "" {
			locTag += fmt.Sprintf(" K%d", t.ZoneID)
		}
		appendAccHistoryLocked(rt, fmt.Sprintf("[%s] %s · %s", t.FSMState, t.StatusText, locTag))
	}

	// Chỉ cập nhật Loot & khởi tạo mốc đếm SKH khi Client đã nạp xong 100% Bag + Box + ItemTemplates + OptionTemplates (t.LootReady):
	// - Tránh khởi tạo knownLootCounts rỗng ở frame đầu đăng nhập khiến toàn bộ đồ SKH cũ trong rương bị báo "NỔ SKH" giả.
	// - Giữ nguyên ma trận SKH cũ trên bảng QLTK trong vài trăm ms lúc tab đang relog.
	if t.LootReady {
		rt.Loot = normLoot
		rt.SKHCount = skhCount
		rt.StarCount = starCount
		maxSeen, initialized := m.knownLootCounts[accountID]
		if !initialized {
			m.knownLootCounts[accountID] = countSKHBySig(normLoot)
		} else {
			newSKH = collectNewlyDroppedSKH(maxSeen, normLoot)
		}
	}
	m.mu.Unlock()

	if t.TitleExpiryMs > 0 {
		_ = m.store.UpdateAccountTitleInfo(accountID, t.TitleName, t.TitleExpiryMs)
	}
	if len(newSKH) > 0 {
		m.onNewSKHDropped(accountID, newSKH)
	}
	m.notifyUI()
}

func (m *Manager) handleEvent(accountID string, e protocol.EventPayload) {
	acc, hasAcc := m.store.GetAccountByID(accountID)
	if !hasAcc {
		_ = m.hub.SendTo(accountID, protocol.ServerCmd{Cmd: "exit"})
		m.hub.Disconnect(accountID)
		return
	}
	uname := acc.Username
	cfg := m.store.GetSettings()

	switch e.Kind {
	case "captcha_result":
		msg := strings.ToLower(strings.TrimSpace(e.Message))
		if msg == "ok" || msg == "wrong" {
			m.reportCaptchaOutcome(accountID, msg == "ok")
		}
		return
	case "box_full":
		_ = m.store.MarkAccountDone(accountID, true, "Full rương nhà")
		m.mu.Lock()
		delete(m.desiredRunning, accountID)
		rt := m.getOrCreateRuntimeLocked(accountID)
		rt.FSMState = "DONE"
		rt.StatusText = "Full rương nhà"
		appendAccHistoryLocked(rt, "[DONE] Rương nhà đã đầy — đánh dấu hoàn thành")
		m.mu.Unlock()
		m.addLog("LOOT", uname, "Rương nhà đã đầy — đánh dấu hoàn thành!")
		if cfg.TelegramEnabled && cfg.NotifyOnBoxFull {
			go m.telegram.Send(cfg.TelegramBotToken, cfg.TelegramChatID, "boxfull_"+accountID, 10*time.Minute,
				fmt.Sprintf("<b>[%s]</b>\n📦 <b>Full Rương Nhà!</b>\nAcc: <code>%s</code>\n%s",
					html.EscapeString(store.NotifyHeaderText()), html.EscapeString(uname), html.EscapeString(e.Message)))
		}
	case "low_gem":
		m.mu.Lock()
		appendAccHistoryLocked(m.getOrCreateRuntimeLocked(accountID), "[WARN] "+e.Message)
		m.mu.Unlock()
		m.addLog("WARN", uname, e.Message)
		if cfg.TelegramEnabled && cfg.NotifyOnLowGem {
			go m.telegram.Send(cfg.TelegramBotToken, cfg.TelegramChatID, "lowgem_"+accountID, 30*time.Minute,
				fmt.Sprintf("<b>[%s]</b>\n💎 <b>Sắp hết Ngọc!</b>\nAcc: <code>%s</code>\n%s",
					html.EscapeString(store.NotifyHeaderText()), html.EscapeString(uname), html.EscapeString(e.Message)))
		}
	case "skh_drop":
		if e.Item != nil {
			norm := loot.NormalizeItems([]model.LootItem{*e.Item})
			m.mu.Lock()
			if seen, ok := m.knownLootCounts[accountID]; ok {
				for _, it := range norm {
					if it.IsSKH {
						seen[lootItemSig(it)]++
					}
				}
			}
			m.mu.Unlock()
			m.onNewSKHDropped(accountID, norm)
		}
	case "stuck":
		m.mu.Lock()
		appendAccHistoryLocked(m.getOrCreateRuntimeLocked(accountID), "[STUCK] "+e.Message)
		m.mu.Unlock()
		m.addLog("WARN", uname, "Chống kẹt: "+e.Message)
	case "login_status":
		m.mu.Lock()
		rt := m.getOrCreateRuntimeLocked(accountID)
		if rt.FSMState != "DONE" && rt.FSMState != "ERROR" {
			rt.FSMState = "LOGIN"
			rt.StatusText = e.Message
		}
		rt.LastHeartbeat = model.NowUnixMs()
		if e.Message != "" {
			appendAccHistoryLocked(rt, "[LOGIN] "+e.Message)
		}
		m.mu.Unlock()
		if e.Message != "" {
			m.addLog("WARN", uname, e.Message)
		}
	case "login_heartbeat":
		m.mu.Lock()
		rt := m.getOrCreateRuntimeLocked(accountID)
		rt.LastHeartbeat = model.NowUnixMs()
		if e.Message != "" && rt.FSMState == "LOGIN" {
			rt.StatusText = e.Message
		}
		m.mu.Unlock()
	case "title_acquired":
		m.mu.Lock()
		appendAccHistoryLocked(m.getOrCreateRuntimeLocked(accountID), "[TITLE] "+e.Message)
		m.mu.Unlock()
		m.addLog("LOOT", uname, "🏅 "+e.Message)
	case "maint_notice":
		if e.Message != "" {
			m.mu.Lock()
			appendAccHistoryLocked(m.getOrCreateRuntimeLocked(accountID), "[MAINT] "+e.Message)
			m.mu.Unlock()
			m.addLog("WARN", uname, "📢 Server thông báo bảo trì: "+e.Message+" → tiếp tục farm tới mốc ≤ 1 phút!")
		}
	case "server_maintenance":
		// Server báo còn <= 1 phút bảo trì HOẶC đang bảo trì -> đóng hết tab ngay (không cộng Circuit Breaker), tự dò bắt tay NRO mỗi 60s!
		rawMsg := strings.TrimSpace(e.Message)
		isImminent := strings.HasPrefix(rawMsg, "imminent|")
		dispMsg := strings.TrimPrefix(rawMsg, "imminent|")
		waitBeforeProbe := 60 * time.Second
		reasonText := "Server đang bảo trì — tự dò bắt tay NRO mỗi 60s"
		if isImminent {
			// Server vừa báo còn <= 1 phút nữa mới tắt -> chờ 2 phút cho server sập hẳn rồi mới bắt đầu dò mỗi 60s
			waitBeforeProbe = 2 * time.Minute
			reasonText = "Server bảo trì (≤ 1p) — đã đóng tab, bắt đầu dò mỗi 60s sau 2p"
		}
		m.mu.Lock()
		appendAccHistoryLocked(m.getOrCreateRuntimeLocked(accountID), "[MAINT] "+dispMsg)
		alreadyDyn := m.dynamicMaintActive
		m.dynamicMaintActive = true
		m.inMaintenance = true
		m.dynamicMaintUntil = time.Now().Add(waitBeforeProbe)
		m.lastMaintProbeAt = time.Time{}
		m.maintReason = reasonText
		m.mu.Unlock()
		if !alreadyDyn {
			if isImminent {
				m.addLog("WARN", uname, "⏰ Server báo bảo trì còn ≤ 1 phút ("+dispMsg+") → tự đóng toàn bộ tab nghỉ, bắt đầu dò bắt tay NRO mỗi 60s sau 2 phút!")
			} else {
				m.addLog("WARN", uname, "🌙 Server đang bảo trì ("+dispMsg+") → tự đóng toàn bộ tab cho VPS nghỉ, dò bắt tay NRO mỗi 60s!")
			}
			go m.stopAllTabsInternal("Server bảo trì (tự dò mở lại mỗi 60s)", true)
		}
	case "fatal_error":
		reason := strings.TrimSpace(e.Message)
		if reason == "" {
			reason = "Lỗi đăng nhập nghiêm trọng (sai mật khẩu / khóa acc)"
		}
		m.mu.Lock()
		fatalSeq := m.launchSeq[accountID]
		delete(m.desiredRunning, accountID)
		m.fatalErrors[accountID] = reason
		rt := m.getOrCreateRuntimeLocked(accountID)
		rt.FSMState = "ERROR"
		rt.LastError = reason
		rt.StatusText = reason
		appendAccHistoryLocked(rt, "[ERROR] "+reason)
		m.mu.Unlock()
		m.addLog("ERROR", uname, "Dừng auto-relog: "+reason)
		if cfg.TelegramEnabled {
			go m.telegram.Send(cfg.TelegramBotToken, cfg.TelegramChatID, "fatal_"+accountID, 30*time.Minute,
				fmt.Sprintf("<b>[%s]</b>\n⛔ <b>Lỗi Đăng Nhập (Đã dừng tự relog)</b>\nAcc: <code>%s</code>\nLý do: %s",
					html.EscapeString(store.NotifyHeaderText()), html.EscapeString(uname), html.EscapeString(reason)))
		}
		go func() {
			select {
			case <-time.After(1500 * time.Millisecond):
			case <-m.ctx.Done():
				return
			}
			m.mu.RLock()
			sameSeq := m.launchSeq[accountID] == fatalSeq
			m.mu.RUnlock()
			if sameSeq {
				m.StopOne(accountID, reason)
			}
		}()
	default:
		if e.Message != "" {
			m.addLog("INFO", uname, e.Message)
		}
	}
	m.notifyUI()
}

func (m *Manager) handleDisconnect(accountID string) {
	m.clearCaptchaFeedback(accountID)
	_, exists := m.store.GetAccountByID(accountID)
	m.mu.Lock()
	if !exists {
		delete(m.runtimes, accountID)
		delete(m.desiredRunning, accountID)
		delete(m.restartTimes, accountID)
		delete(m.fatalErrors, accountID)
		delete(m.knownLootCounts, accountID)
		delete(m.ramHighSince, accountID)
		delete(m.ramLastTrimAt, accountID)
		delete(m.headlessLastTrimAt, accountID)
		delete(m.launchModeOverride, accountID)
		delete(m.launching, accountID)
		delete(m.stopping, accountID)
		delete(m.launchSeq, accountID)
	} else if rt, ok := m.runtimes[accountID]; ok {
		rt.Connected = false
		if !launcher.IsProcessAlive(rt.PID) {
			rt.Running = false
			rt.PID = 0
			rt.HWND = 0
			if rt.FSMState != "DONE" && rt.FSMState != "ERROR" {
				rt.FSMState = "IDLE"
				rt.StatusText = "Đã ngắt kết nối"
			}
		}
	}
	m.mu.Unlock()
	m.notifyUI()
}

func (m *Manager) onNewSKHDropped(accountID string, items []model.LootItem) {
	acc, ok := m.store.GetAccountByID(accountID)
	if !ok {
		return
	}
	sv, _ := m.store.GetServerByID(acc.ServerID)
	cfg := m.store.GetSettings()

	for _, it := range items {
		if !it.IsSKH {
			continue
		}
		_ = m.store.AppendLootHistory(model.LootHistoryEntry{
			ID:         fmt.Sprintf("%d_%s", model.NowUnixMs(), accountID),
			AccountID:  accountID,
			Username:   acc.Username,
			ServerName: sv.Name,
			Item:       it,
			FoundAt:    model.NowUnixMs(),
		})
		starTxt := ""
		if it.Stars > 0 {
			starTxt = fmt.Sprintf(" (%d sao)", it.Stars)
		}
		m.addLog("LOOT", acc.Username, fmt.Sprintf("NỔ SKH: %s — Set %s%s", it.Name, it.SetName, starTxt))
		if cfg.TelegramEnabled && cfg.NotifyOnSKH {
			msg := fmt.Sprintf("<b>[%s]</b>\n🔥 <b>NỔ ĐỒ SET KÍCH HOẠT!</b>\nAcc: <code>%s</code> (%s)\nMón: <b>%s</b>\nBộ: <b>Set %s</b>%s",
				html.EscapeString(store.NotifyHeaderText()),
				html.EscapeString(acc.Username),
				html.EscapeString(sv.Name),
				html.EscapeString(it.Name),
				html.EscapeString(it.SetName),
				html.EscapeString(starTxt))
			go m.telegram.Send(cfg.TelegramBotToken, cfg.TelegramChatID, "", 0, msg)
		}
	}

	if cfg.TelegramEnabled && cfg.NotifyOnFullSet {
		rep := m.GetLootReport()
		for _, gs := range rep.GlobalSets {
			if gs.CompleteSets > 0 {
				go m.telegram.Send(cfg.TelegramBotToken, cfg.TelegramChatID,
					fmt.Sprintf("fullset_%s_%d", gs.SetName, gs.CompleteSets), 1*time.Hour,
					fmt.Sprintf("<b>[%s]</b>\n🏆 <b>ĐỦ 5/5 SET %s (%s)!</b>\nTổng bộ hoàn chỉnh hiện có: <b>%d bộ</b>",
						html.EscapeString(store.NotifyHeaderText()),
						html.EscapeString(gs.SetName),
						html.EscapeString(gs.Planet),
						gs.CompleteSets))
			}
		}
	}
}
