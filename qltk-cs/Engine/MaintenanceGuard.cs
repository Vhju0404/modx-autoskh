using System;
using System.Collections.Generic;
using System.Linq;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.Engine
{
    public sealed class MaintResumeItem
    {
        public string AccountId;
        public bool Headless;
    }

    public sealed class MaintProbeJob
    {
        public string ServerId;
        public string ServerName;
        public string Host;
        public int Port;
    }

    public sealed class MaintTickAction
    {
        public bool DailyPausedNow;
        public bool DailyResumedNow;
        public string DailyReason = "";
        public List<string> PauseServerIds = new List<string>();
        public Dictionary<string, string> PauseServerReasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<MaintProbeJob> ProbesToRun = new List<MaintProbeJob>();
        public List<MaintResumeItem> ResumeAccounts = new List<MaintResumeItem>();
        public List<string> Logs = new List<string>();
    }

    public sealed class ServerMaintEntry
    {
        public string ServerId = "";
        public string ServerName = "";
        public string Host = "";
        public int Port = 14445;
        public long CountdownTargetMs;
        public string CountdownNotice = "";
        public long LastNoticeLogMs;
        public bool Active;
        public string Reason = "";
        public long PausedAtMs;
        public long ResumeAfterMs;
        public long LastProbeMs;
        public bool ProbeInFlight;
        public Dictionary<string, bool> QueuedAccounts = new Dictionary<string, bool>();
    }

    /// <summary>
    /// Per-server Smart Maintenance Guard (Mod PC / Auto Up Zin grade):
    /// - Isolates maintenance by server_id so SV7 maintenance never interrupts Super 3 accounts.
    /// - Parses countdown notices (`rem_secs|text`), exits `MaintExitBeforeMin` early, and remembers exact running accounts (both manual & auto-rotate).
    /// - Supports `"Đăng nhập khi bảo trì"` (`MaintLoginOnMaint`) queuing & auto-resuming via Fresh DNS `-27` probes every 20s.
    /// </summary>
    public sealed class MaintenanceGuard
    {
        public const long ProbeIntervalMs = 20_000;
        public const long MinPauseBeforeProbeMs = 15_000;

        private readonly Dictionary<string, ServerMaintEntry> _servers =
            new Dictionary<string, ServerMaintEntry>(StringComparer.OrdinalIgnoreCase);
        private bool _dailyActive;
        private string _dailyReason = "";
        private readonly Dictionary<string, bool> _dailyQueued = new Dictionary<string, bool>();

        public static string NormalizeServerId(string serverId)
        {
            return string.IsNullOrWhiteSpace(serverId) ? "sv1" : serverId.Trim().ToLowerInvariant();
        }

        public static string ShiftHhMmEarlier(string hhmm, int minusMin)
        {
            int m = FleetManager.ParseHhMm(hhmm);
            if (m < 0) return hhmm;
            int shifted = (m - Math.Max(0, minusMin)) % 1440;
            if (shifted < 0) shifted += 1440;
            return string.Format("{0:00}:{1:00}", shifted / 60, shifted % 60);
        }

        public static bool ParseCountdownPayload(string payload, out int remSecs, out string rawText)
        {
            remSecs = -1;
            rawText = payload ?? "";
            if (string.IsNullOrWhiteSpace(payload)) return false;
            int sep = payload.IndexOf('|');
            if (sep <= 0) return false;
            if (!int.TryParse(payload.Substring(0, sep).Trim(), out remSecs) || remSecs < 0) return false;
            rawText = payload.Substring(sep + 1).Trim();
            return true;
        }

        private ServerMaintEntry GetOrCreate(string serverId, string serverName, string host, int port)
        {
            string key = NormalizeServerId(serverId);
            ServerMaintEntry e;
            if (!_servers.TryGetValue(key, out e))
            {
                e = new ServerMaintEntry { ServerId = key };
                _servers[key] = e;
            }
            if (!string.IsNullOrWhiteSpace(serverName)) e.ServerName = serverName;
            if (!string.IsNullOrWhiteSpace(host)) e.Host = host;
            if (port > 0) e.Port = port;
            if (string.IsNullOrEmpty(e.ServerName)) e.ServerName = key.ToUpperInvariant();
            return e;
        }

        public bool OnCountdown(
            string serverId, string serverName, string host, int port,
            int remSecs, string rawText, AppSettings st, long nowMs,
            out bool shouldLogNotice, out string pauseReason)
        {
            shouldLogNotice = false;
            pauseReason = "";
            if (!st.MaintSmartEnabled) return false;
            var e = GetOrCreate(serverId, serverName, host, port);
            long targetMs = nowMs + Math.Max(0, remSecs) * 1000L;
            if (e.CountdownTargetMs == 0 || Math.Abs(e.CountdownTargetMs - targetMs) > 45_000 || targetMs < e.CountdownTargetMs)
            {
                e.CountdownTargetMs = targetMs;
                e.CountdownNotice = rawText ?? "";
            }
            if (nowMs - e.LastNoticeLogMs >= 30_000)
            {
                e.LastNoticeLogMs = nowMs;
                shouldLogNotice = true;
            }

            long leadMs = Math.Max(1, st.MaintExitBeforeMin) * 60_000L;
            if (!e.Active && remSecs * 1000L <= leadMs)
            {
                pauseReason = string.Format("{0}: bảo trì sau {1}s — chủ động thoát sớm ({2})",
                    e.ServerName, remSecs, string.IsNullOrEmpty(rawText) ? "đếm ngược" : rawText);
                ActivateServerLocked(e, pauseReason, st, nowMs);
                return true;
            }
            return false;
        }

        public bool OnServerMaintenance(
            string serverId, string serverName, string host, int port,
            string reason, AppSettings st, long nowMs, out string resolvedReason)
        {
            var e = GetOrCreate(serverId, serverName, host, port);
            resolvedReason = string.Format("{0}: {1}", e.ServerName,
                string.IsNullOrWhiteSpace(reason) ? "Server đang bảo trì" : reason.Trim());
            if (!st.MaintSmartEnabled) return false;
            bool newlyActivated = !e.Active;
            ActivateServerLocked(e, resolvedReason, st, nowMs);
            return newlyActivated;
        }

        private static void ActivateServerLocked(ServerMaintEntry e, string reason, AppSettings st, long nowMs)
        {
            e.Active = true;
            e.Reason = reason;
            if (e.PausedAtMs == 0) e.PausedAtMs = nowMs;
            long reloginMs = Math.Max(5, st.MaintReloginAfterMin) * 60_000L;
            long targetResume = nowMs + reloginMs;
            if (e.ResumeAfterMs < targetResume) e.ResumeAfterMs = targetResume;
            e.CountdownTargetMs = 0;
        }

        public void RememberAccountsForServer(string serverId, IEnumerable<MaintResumeItem> runningOnServer)
        {
            string key = NormalizeServerId(serverId);
            ServerMaintEntry e;
            if (!_servers.TryGetValue(key, out e)) return;
            foreach (var it in runningOnServer)
            {
                if (!string.IsNullOrEmpty(it.AccountId)) e.QueuedAccounts[it.AccountId] = it.Headless;
            }
        }

        public void RememberAccountsForDaily(IEnumerable<MaintResumeItem> runningAll)
        {
            foreach (var it in runningAll)
            {
                if (!string.IsNullOrEmpty(it.AccountId)) _dailyQueued[it.AccountId] = it.Headless;
            }
        }

        public void QueueAccount(string accountId, string serverId, string serverName, string host, int port, bool headless)
        {
            if (string.IsNullOrEmpty(accountId)) return;
            if (_dailyActive)
            {
                _dailyQueued[accountId] = headless;
                return;
            }
            var e = GetOrCreate(serverId, serverName, host, port);
            e.QueuedAccounts[accountId] = headless;
        }

        public void RemoveAccount(string accountId)
        {
            if (string.IsNullOrEmpty(accountId)) return;
            _dailyQueued.Remove(accountId);
            foreach (var e in _servers.Values) e.QueuedAccounts.Remove(accountId);
        }

        public bool IsServerInMaintenance(string serverId)
        {
            if (_dailyActive) return true;
            ServerMaintEntry e;
            return _servers.TryGetValue(NormalizeServerId(serverId), out e) && e.Active;
        }

        public string GetBlockReasonForServer(string serverId)
        {
            if (_dailyActive) return _dailyReason;
            ServerMaintEntry e;
            if (_servers.TryGetValue(NormalizeServerId(serverId), out e) && e.Active) return e.Reason;
            return "";
        }

        public bool HasAnyActiveMaintenance()
        {
            return _dailyActive || _servers.Values.Any(s => s.Active);
        }

        public int QueuedAccountCount()
        {
            var ids = new HashSet<string>(_dailyQueued.Keys);
            foreach (var s in _servers.Values)
            {
                if (s.Active) foreach (var id in s.QueuedAccounts.Keys) ids.Add(id);
            }
            return ids.Count;
        }

        public string BuildBannerText(long nowMs)
        {
            var parts = new List<string>();
            if (_dailyActive && !string.IsNullOrEmpty(_dailyReason)) parts.Add(_dailyReason);
            foreach (var s in _servers.Values)
            {
                if (s.Active)
                {
                    long remSec = Math.Max(0, (s.ResumeAfterMs - nowMs) / 1000L);
                    parts.Add(string.Format("{0} (hẹn tối đa {1}p{2:00}s · dò -27 tự mở)",
                        s.ServerName, remSec / 60, remSec % 60));
                }
                else if (s.CountdownTargetMs > nowMs)
                {
                    long remSec = Math.Max(0, (s.CountdownTargetMs - nowMs) / 1000L);
                    parts.Add(string.Format("{0} sắp bảo trì sau {1}p{2:00}s", s.ServerName, remSec / 60, remSec % 60));
                }
            }
            int q = QueuedAccountCount();
            if (parts.Count == 0) return "";
            string core = string.Join(" | ", parts);
            return q > 0 ? string.Format("{0} — Đang giữ {1} acc tự vào lại", core, q) : core;
        }

        public bool HasAnyBanner(long nowMs)
        {
            return _dailyActive || _servers.Values.Any(s => s.Active || s.CountdownTargetMs > nowMs);
        }

        public MaintTickAction Tick(AppSettings st, long nowMs, int nowMinVn)
        {
            var act = new MaintTickAction();

            // 1. Daily VN maintenance window with MaintExitBeforeMin lead-time
            bool wantDaily = false;
            string dailyStartEff = st.MaintenanceStart;
            if (st.MaintenanceEnabled)
            {
                if (st.MaintSmartEnabled && st.MaintExitBeforeMin > 0)
                    dailyStartEff = ShiftHhMmEarlier(st.MaintenanceStart, st.MaintExitBeforeMin);
                wantDaily = FleetManager.IsTimeInWindow(nowMinVn, dailyStartEff, st.MaintenanceEnd);
            }
            if (wantDaily && !_dailyActive)
            {
                _dailyActive = true;
                _dailyReason = string.Format("Bảo trì lịch VN {0}–{1} (thoát sớm từ {2})",
                    st.MaintenanceStart, st.MaintenanceEnd, dailyStartEff);
                act.DailyPausedNow = true;
                act.DailyReason = _dailyReason;
            }
            else if (!wantDaily && _dailyActive)
            {
                _dailyActive = false;
                _dailyReason = "";
                act.DailyResumedNow = true;
                foreach (var kv in _dailyQueued)
                    act.ResumeAccounts.Add(new MaintResumeItem { AccountId = kv.Key, Headless = kv.Value });
                _dailyQueued.Clear();
                act.Logs.Add("Hết khung giờ bảo trì VN — tự động đăng nhập lại " + act.ResumeAccounts.Count + " acc!");
            }

            // 2. Per-server countdown triggers, timeout resumes & async -27 probes
            long leadMs = Math.Max(1, st.MaintExitBeforeMin) * 60_000L;
            foreach (var e in _servers.Values)
            {
                if (!e.Active && e.CountdownTargetMs > 0)
                {
                    if (!st.MaintSmartEnabled)
                    {
                        e.CountdownTargetMs = 0;
                        continue;
                    }
                    long remMs = e.CountdownTargetMs - nowMs;
                    if (remMs <= leadMs)
                    {
                        string reason = string.Format("{0}: chạm ngưỡng thoát sớm {1}p trước bảo trì",
                            e.ServerName, st.MaintExitBeforeMin);
                        ActivateServerLocked(e, reason, st, nowMs);
                        act.PauseServerIds.Add(e.ServerId);
                        act.PauseServerReasons[e.ServerId] = reason;
                    }
                    continue;
                }

                if (!e.Active) continue;

                // If daily schedule is currently active, hold probes until daily schedule ends
                if (_dailyActive) continue;

                if (nowMs >= e.ResumeAfterMs)
                {
                    int n = DrainServerResumeLocked(e, act.ResumeAccounts);
                    act.Logs.Add(string.Format("{0}: hết thời gian hẹn bảo trì -> mở lại ({1} acc)", e.ServerName, n));
                    continue;
                }

                if (st.MaintAutoProbeRelogin
                    && !e.ProbeInFlight
                    && !string.IsNullOrEmpty(e.Host)
                    && e.Port > 0
                    && nowMs - e.PausedAtMs >= MinPauseBeforeProbeMs
                    && nowMs - e.LastProbeMs >= ProbeIntervalMs)
                {
                    e.LastProbeMs = nowMs;
                    e.ProbeInFlight = true;
                    act.ProbesToRun.Add(new MaintProbeJob
                    {
                        ServerId = e.ServerId,
                        ServerName = e.ServerName,
                        Host = e.Host,
                        Port = e.Port
                    });
                }
            }

            return act;
        }

        public List<MaintResumeItem> OnProbeCompleted(string serverId, bool serverOnline, out string logMsg)
        {
            logMsg = "";
            var resume = new List<MaintResumeItem>();
            ServerMaintEntry e;
            if (!_servers.TryGetValue(NormalizeServerId(serverId), out e)) return resume;
            e.ProbeInFlight = false;
            if (!e.Active || !serverOnline || _dailyActive) return resume;
            int n = DrainServerResumeLocked(e, resume);
            logMsg = string.Format("{0} đã mở lại (-27 Fresh DNS OK) -> tự động đăng nhập lại {1} acc!", e.ServerName, n);
            return resume;
        }

        public List<MaintResumeItem> ForceResumeAll()
        {
            var seen = new HashSet<string>();
            var outList = new List<MaintResumeItem>();
            _dailyActive = false;
            _dailyReason = "";
            foreach (var kv in _dailyQueued)
            {
                if (seen.Add(kv.Key)) outList.Add(new MaintResumeItem { AccountId = kv.Key, Headless = kv.Value });
            }
            _dailyQueued.Clear();

            foreach (var e in _servers.Values)
            {
                e.Active = false;
                e.CountdownTargetMs = 0;
                e.PausedAtMs = 0;
                e.ResumeAfterMs = 0;
                e.Reason = "";
                e.ProbeInFlight = false;
                foreach (var kv in e.QueuedAccounts)
                {
                    if (seen.Add(kv.Key)) outList.Add(new MaintResumeItem { AccountId = kv.Key, Headless = kv.Value });
                }
                e.QueuedAccounts.Clear();
            }
            return outList;
        }

        private static int DrainServerResumeLocked(ServerMaintEntry e, List<MaintResumeItem> dst)
        {
            e.Active = false;
            e.CountdownTargetMs = 0;
            e.PausedAtMs = 0;
            e.ResumeAfterMs = 0;
            e.Reason = "";
            e.ProbeInFlight = false;
            int cnt = e.QueuedAccounts.Count;
            foreach (var kv in e.QueuedAccounts)
                dst.Add(new MaintResumeItem { AccountId = kv.Key, Headless = kv.Value });
            e.QueuedAccounts.Clear();
            return cnt;
        }
    }
}
