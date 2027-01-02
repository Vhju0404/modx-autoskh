using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.Engine
{
    public sealed partial class FleetManager
    {
        private bool ValidateHello(string accountId, string username, int pid, string sig)
        {
            if (_store.GetAccount(accountId) == null) return false;
            return BrandSig.VerifySessionSig(accountId, sig);
        }

        private void OnHello(string accountId, string username, int pid, string sig)
        {
            var acc = _store.GetAccount(accountId);
            if (acc == null) return;
            var prof = _store.GetProfile(acc.ProfileId);
            var st = _store.GetSettings();

            bool allowed;
            lock (_lock)
            {
                var rt = GetOrCreateRuntimeLocked(accountId);
                allowed = rt.DesiredRun;
                if (allowed)
                {
                    rt.Connected = true;
                    rt.Running = true;
                    if (pid > 0) rt.Pid = pid;
                    rt.LastHeartbeat = TimeUtil.NowUnixMs();
                }
            }
            if (!allowed)
            {
                _hub.SendTo(accountId, "exit", null);
                _hub.Disconnect(accountId);
                return;
            }
            _hub.SendRawProfile(accountId, prof);
            _hub.SendTo(accountId, "session_sync", new Dictionary<string, object> { { "title_expiry_ms", acc.TitleExpiryMs } });
            if (st.PrivacyMode) _hub.SendTo(accountId, "set_privacy", new Dictionary<string, object> { { "enabled", true } });
            AddLog("INFO", acc.Username, "Kết nối IPC thành công (PID " + pid + ")");
        }

        private void OnTelemetry(string accountId, Dictionary<string, object> p)
        {
            var acc = _store.GetAccount(accountId);
            if (acc == null) return;
            long now = TimeUtil.NowUnixMs();
            int gender = JsonUtil.GetInt(p, "gender");
            string planet = gender == 0 ? "TĐ" : (gender == 1 ? "NM" : "XD");
            bool lootReady = JsonUtil.GetBool(p, "loot_ready");
            var lootList = new List<LootItem>();
            var rawLoot = JsonUtil.GetArr(p, "loot");
            if (rawLoot != null)
            {
                foreach (var itemObj in rawLoot)
                {
                    var d = itemObj as Dictionary<string, object>;
                    if (d == null) continue;
                    lootList.Add(new LootItem
                    {
                        TemplateId = JsonUtil.GetInt(d, "template_id"),
                        Name = JsonUtil.GetStr(d, "name"),
                        Type = JsonUtil.GetInt(d, "type"),
                        Slot = JsonUtil.GetStr(d, "slot"),
                        IsSKH = JsonUtil.GetBool(d, "is_skh"),
                        SetName = JsonUtil.GetStr(d, "set_name"),
                        Stars = JsonUtil.GetInt(d, "stars"),
                        Location = JsonUtil.GetStr(d, "location", "bag")
                    });
                }
            }
            lootList = LootAnalyzer.NormalizeItems(lootList);

            string titleName = JsonUtil.GetStr(p, "title_name");
            long titleExpiry = JsonUtil.GetLong(p, "title_expiry_ms");
            if (titleExpiry > acc.TitleExpiryMs || (!string.IsNullOrEmpty(titleName) && titleName != acc.TitleName))
                _store.UpdateAccountTitle(accountId, titleName, titleExpiry);

            var newDrops = new List<LootItem>();
            lock (_lock)
            {
                var rt = GetOrCreateRuntimeLocked(accountId);
                if (!rt.DesiredRun) return;
                rt.Connected = true;
                rt.Running = true;
                rt.LastHeartbeat = now;
                rt.CharName = JsonUtil.GetStr(p, "char_name");
                rt.Gender = gender;
                rt.Planet = string.IsNullOrEmpty(rt.CharName) ? "" : planet;
                rt.MapId = JsonUtil.GetInt(p, "map_id", -1);
                rt.MapName = JsonUtil.GetStr(p, "map_name");
                rt.ZoneId = JsonUtil.GetInt(p, "zone_id", -1);
                rt.ZonePlayers = JsonUtil.GetInt(p, "zone_players");
                rt.ZoneMax = JsonUtil.GetInt(p, "zone_max", 15);
                rt.CX = JsonUtil.GetInt(p, "cx");
                rt.CY = JsonUtil.GetInt(p, "cy");
                rt.InPrivateMap = JsonUtil.GetBool(p, "in_private_map");
                rt.TicketRemain = JsonUtil.GetStr(p, "ticket_remain");
                rt.LastExpSec = JsonUtil.GetInt(p, "last_exp_sec", -1);
                rt.HitsPerMin = JsonUtil.GetInt(p, "hits_per_min");
                rt.TotalHits = JsonUtil.GetLong(p, "total_hits");
                rt.TargetMob = JsonUtil.GetStr(p, "target_mob");
                rt.ActiveSkill = JsonUtil.GetStr(p, "active_skill");
                rt.HP = JsonUtil.GetLong(p, "hp");
                rt.HPMax = JsonUtil.GetLong(p, "hp_max");
                rt.MP = JsonUtil.GetLong(p, "mp");
                rt.MPMax = JsonUtil.GetLong(p, "mp_max");
                rt.Power = JsonUtil.GetLong(p, "power");
                rt.Gold = JsonUtil.GetLong(p, "gold");
                rt.Gem = JsonUtil.GetInt(p, "gem");
                rt.GemLock = JsonUtil.GetInt(p, "gem_lock");
                rt.TDLTMinutes = JsonUtil.GetInt(p, "tdlt_minutes");
                rt.HasTDLTActive = JsonUtil.GetBool(p, "has_tdlt_active");
                rt.HasLuckyGrass = JsonUtil.GetBool(p, "has_lucky_grass");
                rt.IsNewMember = JsonUtil.GetBool(p, "is_new_member");
                rt.MamRemain = JsonUtil.GetStr(p, "mam_remain");
                rt.LuckPercent = JsonUtil.GetInt(p, "luck_percent");
                rt.LuckDetail = JsonUtil.GetStr(p, "luck_detail");
                rt.TitleName = titleName;
                rt.TitleRemain = JsonUtil.GetStr(p, "title_remain");
                rt.TitleExpiryMs = titleExpiry;
                rt.BagUsed = JsonUtil.GetInt(p, "bag_used");
                rt.BagMax = JsonUtil.GetInt(p, "bag_max");
                rt.BoxUsed = JsonUtil.GetInt(p, "box_used");
                rt.BoxMax = JsonUtil.GetInt(p, "box_max");
                rt.FsmState = JsonUtil.GetStr(p, "fsm_state", rt.FsmState);
                rt.StatusText = JsonUtil.GetStr(p, "status_text", rt.StatusText);
                rt.Paused = JsonUtil.GetBool(p, "paused");
                rt.BlackScreen = JsonUtil.GetBool(p, "black_screen");
                string ap = JsonUtil.GetStr(p, "active_proxy");
                if (!string.IsNullOrEmpty(ap)) rt.ActiveProxy = ap;

                if (lootReady)
                {
                    HashSet<string> known;
                    bool firstScan = !_knownLootKeys.TryGetValue(accountId, out known);
                    if (firstScan) { known = new HashSet<string>(); _knownLootKeys[accountId] = known; }
                    var curKeys = new HashSet<string>();
                    foreach (var it in lootList)
                    {
                        string key = string.Format("{0}:{1}:{2}:{3}", it.TemplateId, it.SetName, it.Stars, it.Location);
                        curKeys.Add(key);
                        if (!firstScan && !known.Contains(key) && it.IsSKH) newDrops.Add(it);
                    }
                    known.UnionWith(curKeys);
                    rt.Loot = lootList;
                    rt.SKHCount = lootList.Count(x => x.IsSKH);
                    rt.StarCount = lootList.Count(x => !x.IsSKH && x.Stars > 0);
                }
            }

            if (newDrops.Count > 0)
            {
                var sv = _store.GetServer(acc.ServerId);
                var st = _store.GetSettings();
                foreach (var it in newDrops)
                {
                    _store.AppendLootHistory(new LootHistoryEntry
                    {
                        AccountId = acc.Id, Username = acc.Username, ServerName = sv != null ? sv.Name : acc.ServerId,
                        Item = it, FoundAt = now
                    });
                    string msg = string.Format("RỚT SKH [{0}] {1} ({2})", it.SetName, it.Name, it.Slot);
                    AddLog("LOOT", acc.Username, msg);
                    if (st.TelegramEnabled && st.NotifyOnSKH)
                        TelegramClient.SendAsync(st.TelegramBotToken, st.TelegramChatId, "[AutoSKH] " + acc.Username + " (" + (sv != null ? sv.Name : "") + "): " + msg);
                }
            }
        }

        private void OnEvent(string accountId, string kind, string message)
        {
            var acc = _store.GetAccount(accountId);
            string uname = acc != null ? acc.Username : accountId;
            var st = _store.GetSettings();

            lock (_lock)
            {
                var rt = GetOrCreateRuntimeLocked(accountId);
                rt.LastHeartbeat = TimeUtil.NowUnixMs();
                if (!string.IsNullOrEmpty(message))
                {
                    rt.RecentEvents.Insert(0, TimeUtil.NowVietnam().ToString("HH:mm:ss") + " [" + kind + "] " + message);
                    if (rt.RecentEvents.Count > 25) rt.RecentEvents.RemoveRange(25, rt.RecentEvents.Count - 25);
                }
            }

            if (kind == "login_heartbeat")
            {
                if (!string.IsNullOrEmpty(message))
                    lock (_lock) { GetOrCreateRuntimeLocked(accountId).StatusText = message; }
                return;
            }
            if (kind == "captcha_result")
            {
                string sid = null;
                lock (_lock)
                {
                    if (_pendingCaptchaSamples.TryGetValue(accountId, out sid)) _pendingCaptchaSamples.Remove(accountId);
                }
                if (!string.IsNullOrEmpty(sid))
                {
                    bool ok = string.Equals(message, "ok", StringComparison.OrdinalIgnoreCase);
                    ThreadPool.QueueUserWorkItem(_ => CaptchaClient.SendFeedback(st.CaptchaUrl, st.CaptchaApiKey, sid, ok));
                }
                return;
            }
            if (kind == "box_full")
            {
                AddLog("WARN", uname, message);
                var prof = acc != null ? _store.GetProfile(acc.ProfileId) : null;
                if (prof != null && prof.OnBoxFull == "mark_done_rotate") _store.MarkAccountDone(accountId, true, message);
                if (st.TelegramEnabled && st.NotifyOnBoxFull)
                    TelegramClient.SendAsync(st.TelegramBotToken, st.TelegramChatId, "[AutoSKH] " + uname + ": " + message);
            }
            else if (kind == "low_gem")
            {
                AddLog("WARN", uname, message);
                if (st.TelegramEnabled && st.NotifyOnLowGem)
                    TelegramClient.SendAsync(st.TelegramBotToken, st.TelegramChatId, "[AutoSKH] " + uname + ": " + message);
            }
            else if (kind == "maint_countdown")
            {
                int remSecs; string rawTxt;
                if (MaintenanceGuard.ParseCountdownPayload(message, out remSecs, out rawTxt))
                {
                    string svId = acc != null ? acc.ServerId : "sv1";
                    var sv = _store.GetServer(svId);
                    string svName = sv != null ? sv.Name : svId;
                    string host = sv != null ? sv.Host : "";
                    int port = sv != null ? sv.Port : 14445;
                    bool logNotice, triggerPause;
                    string pauseReason;
                    lock (_lock)
                    {
                        triggerPause = _maint.OnCountdown(svId, svName, host, port, remSecs, rawTxt, st, TimeUtil.NowUnixMs(), out logNotice, out pauseReason);
                    }
                    if (logNotice)
                        AddLog("WARN", uname, string.Format("[Bảo trì {0}] Đếm ngược {1}s: {2}", svName, remSecs, rawTxt));
                    if (triggerPause)
                        PauseServerAccountsForMaintenance(svId, pauseReason, st);
                }
            }
            else if (kind == "server_maintenance")
            {
                string svId = acc != null ? acc.ServerId : "sv1";
                var sv = _store.GetServer(svId);
                string svName = sv != null ? sv.Name : svId;
                string host = sv != null ? sv.Host : "";
                int port = sv != null ? sv.Port : 14445;
                string resolved;
                bool newlyActivated;
                lock (_lock)
                {
                    newlyActivated = _maint.OnServerMaintenance(svId, svName, host, port, message, st, TimeUtil.NowUnixMs(), out resolved);
                }
                AddLog("WARN", uname, "Server báo bảo trì: " + resolved);
                if (newlyActivated)
                    PauseServerAccountsForMaintenance(svId, resolved, st);
                else if (st.MaintSmartEnabled)
                {
                    // Account itself just hit maintenance while server already paused: remember & mark MAINT
                    bool wasHeadless = true;
                    lock (_lock)
                    {
                        AccountRuntime rt;
                        if (_runtimes.TryGetValue(accountId, out rt)) wasHeadless = rt.Headless;
                        _maint.QueueAccount(accountId, svId, svName, host, port, wasHeadless);
                    }
                    StopAccount(accountId, "🌙 Đang bảo trì — tự vào khi mở", "MAINT", true);
                }
            }
            else if (kind == "fatal_error")
            {
                SetRuntimeError(accountId, message);
                AddLog("ERROR", uname, "Lỗi đăng nhập nghiêm trọng: " + message);
            }
            else if (kind == "title_acquired")
            {
                AddLog("LOOT", uname, message);
                _store.UpdateAccountTitle(accountId, "Tay nhanh hơn não", TimeUtil.NowUnixMs() + 7L * 86400000L);
            }
            else if (!string.IsNullOrEmpty(message))
            {
                AddLog(kind == "stuck" ? "WARN" : "INFO", uname, message);
            }
        }

        private void OnCaptcha(string accountId, string reqId, string imgB64, string hint)
        {
            var acc = _store.GetAccount(accountId);
            string uname = acc != null ? acc.Username : accountId;
            var st = _store.GetSettings();
            if (!st.CaptchaAutoSolve)
            {
                AddLog("WARN", uname, "Gặp Captcha nhưng Tự giải Captcha đang tắt");
                return;
            }
            AddLog("INFO", uname, "Đang gửi Captcha giải tự động...");
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var res = CaptchaClient.SolveBase64(st.CaptchaUrl, st.CaptchaApiKey, imgB64);
                if (!string.IsNullOrEmpty(res.Answer))
                {
                    if (!string.IsNullOrEmpty(res.SampleId))
                        lock (_lock) { _pendingCaptchaSamples[accountId] = res.SampleId; }
                    _hub.SendTo(accountId, "captcha_answer", new Dictionary<string, object> { { "request_id", reqId }, { "answer", res.Answer } });
                    AddLog("INFO", uname, string.Format("Giải Captcha OK: {0} ({1}ms)", res.Answer, res.LatencyMs));
                }
                else
                {
                    AddLog("WARN", uname, "Giải Captcha lỗi: " + res.Error);
                }
            });
        }

        private void OnDisconnect(string accountId)
        {
            lock (_lock)
            {
                AccountRuntime rt;
                if (_runtimes.TryGetValue(accountId, out rt)) rt.Connected = false;
            }
        }

        private void OnSwarmAccountExited(string accountId, string reason)
        {
            var acc = _store.GetAccount(accountId);
            string uname = acc != null ? acc.Username : accountId;
            bool logErr = false;
            lock (_lock)
            {
                AccountRuntime rt;
                if (_runtimes.TryGetValue(accountId, out rt))
                {
                    if (rt.FsmState == "MAINT")
                    {
                        rt.Running = false;
                        rt.Launching = false;
                        rt.Connected = false;
                        rt.Pid = 0;
                        return;
                    }
                    bool cleanStop = !rt.DesiredRun
                        || string.IsNullOrEmpty(reason)
                        || reason.IndexOf("stopped", StringComparison.OrdinalIgnoreCase) >= 0;
                    rt.DesiredRun = false;
                    rt.Launching = false;
                    rt.Running = false;
                    rt.Connected = false;
                    rt.Pid = 0;
                    if (!cleanStop)
                    {
                        rt.FsmState = "ERROR";
                        rt.StatusText = reason;
                        rt.LastError = reason;
                        logErr = true;
                    }
                    else
                    {
                        rt.FsmState = "IDLE";
                        if (string.IsNullOrEmpty(rt.StatusText) || rt.StatusText.StartsWith("Đang"))
                            rt.StatusText = "Đã dừng";
                    }
                }
            }
            if (logErr)
                AddLog("WARN", uname, "Swarm thoát: " + reason);
        }
    }
}
