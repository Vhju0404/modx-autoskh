using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.Engine
{
    public sealed partial class FleetManager
    {
        public static bool IsTimeInWindow(int nowMin, string startHhMm, string endHhMm)
        {
            int s = ParseHhMm(startHhMm);
            int e = ParseHhMm(endHhMm);
            if (s < 0 || e < 0) return false;
            if (s <= e) return nowMin >= s && nowMin < e;
            return nowMin >= s || nowMin < e; // midnight wrap e.g. 16:30 -> 00:30
        }

        public static int ParseHhMm(string hhmm)
        {
            if (string.IsNullOrWhiteSpace(hhmm)) return -1;
            var parts = hhmm.Trim().Split(':');
            int h, m;
            if (parts.Length != 2 || !int.TryParse(parts[0], out h) || !int.TryParse(parts[1], out m)) return -1;
            if (h < 0 || h > 23 || m < 0 || m > 59) return -1;
            return h * 60 + m;
        }

        private void SupervisorLoop()
        {
            int tickCount = 0;
            while (!_disposed)
            {
                try
                {
                    Thread.Sleep(1000);
                    if (_disposed) break;
                    tickCount++;
                    var st = _store.GetSettings();
                    long now = TimeUtil.NowUnixMs();
                    var vn = TimeUtil.NowVietnam();
                    int nowMin = vn.Hour * 60 + vn.Minute;

                    EvaluateScheduleAndMaintenance(st, now, nowMin);
                    CheckRunningProcessesAndRam(st, now, tickCount);
                    DriveAutoRotation(st, now);
                }
                catch { }
            }
        }

        private void PauseServerAccountsForMaintenance(string serverId, string reason, AppSettings st)
        {
            var accs = _store.GetAccounts();
            string normSv = MaintenanceGuard.NormalizeServerId(serverId);
            var svAccIds = new HashSet<string>(
                accs.Where(a => !a.Done && MaintenanceGuard.NormalizeServerId(a.ServerId) == normSv).Select(a => a.Id));

            var runningOnSv = new List<MaintResumeItem>();
            lock (_lock)
            {
                foreach (var kv in _runtimes)
                {
                    if (kv.Value.Running && svAccIds.Contains(kv.Key))
                        runningOnSv.Add(new MaintResumeItem { AccountId = kv.Key, Headless = kv.Value.Headless });
                }
                _maint.RememberAccountsForServer(normSv, runningOnSv);
            }

            foreach (var it in runningOnSv)
                StopAccount(it.AccountId, "🌙 Bảo trì — tự đăng nhập khi mở", "MAINT", true);

            AddLog("WARN", "SYSTEM", string.Format("Bảo trì thông minh [{0}] — tạm dừng {1} acc, sẽ tự dò -27 và vào lại", reason, runningOnSv.Count));
            if (st.TelegramEnabled && st.MaintNotifyTelegram)
                TelegramClient.SendAsync(st.TelegramBotToken, st.TelegramChatId,
                    string.Format("[AutoSKH] ⏸ Bảo trì: {0} (tạm dừng {1} acc, tự vào lại khi mở)", reason, runningOnSv.Count));
        }

        private void PauseAllAccountsForDailyMaint(string reason, AppSettings st)
        {
            var doneIds = new HashSet<string>(_store.GetAccounts().Where(a => a.Done).Select(a => a.Id));
            var runningAll = new List<MaintResumeItem>();
            lock (_lock)
            {
                foreach (var kv in _runtimes)
                {
                    if (kv.Value.Running && !doneIds.Contains(kv.Key))
                        runningAll.Add(new MaintResumeItem { AccountId = kv.Key, Headless = kv.Value.Headless });
                }
                _maint.RememberAccountsForDaily(runningAll);
            }

            foreach (var it in runningAll)
                StopAccount(it.AccountId, "🌙 Nghỉ bảo trì lịch VN — tự vào lại", "MAINT", true);

            AddLog("INFO", "SYSTEM", reason + " — tạm dừng " + runningAll.Count + " acc (sẽ tự mở lại khi hết giờ)");
            if (st.TelegramEnabled && st.MaintNotifyTelegram)
                TelegramClient.SendAsync(st.TelegramBotToken, st.TelegramChatId,
                    string.Format("[AutoSKH] 🌙 {0} — tạm nghỉ {1} acc", reason, runningAll.Count));
        }

        private void EvaluateScheduleAndMaintenance(AppSettings st, long now, int nowMin)
        {
            bool schedOut = false;
            if (st.ScheduleEnabled && st.ScheduleWindows != null && st.ScheduleWindows.Count > 0)
                schedOut = !st.ScheduleWindows.Any(w => IsTimeInWindow(nowMin, w.Start, w.End));

            MaintTickAction act;
            lock (_lock)
            {
                _outsideSchedule = schedOut;
                _schedReason = schedOut ? ("Ngoài khung giờ lịch ca (VN " + TimeUtil.NowVietnam().ToString("HH:mm") + ")") : "";
                act = _maint.Tick(st, now, nowMin);
            }

            if (act.DailyPausedNow)
                PauseAllAccountsForDailyMaint(act.DailyReason, st);

            foreach (var svId in act.PauseServerIds)
            {
                string r = act.PauseServerReasons.ContainsKey(svId) ? act.PauseServerReasons[svId] : "Bảo trì server";
                PauseServerAccountsForMaintenance(svId, r, st);
            }

            foreach (var log in act.Logs) AddLog("INFO", "SYSTEM", log);
            if (act.ResumeAccounts.Count > 0)
                ScheduleResumeMaintAccounts(act.ResumeAccounts);

            foreach (var job in act.ProbesToRun)
            {
                var j = job;
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    bool online = ProxyUtil.ProbeNroServerDirect(j.Host, j.Port, 4000);
                    string logMsg;
                    List<MaintResumeItem> toResume;
                    lock (_lock)
                    {
                        toResume = _maint.OnProbeCompleted(j.ServerId, online, out logMsg);
                    }
                    if (!string.IsNullOrEmpty(logMsg))
                    {
                        AddLog("INFO", "SYSTEM", logMsg);
                        if (st.TelegramEnabled && st.MaintNotifyTelegram)
                            TelegramClient.SendAsync(st.TelegramBotToken, st.TelegramChatId, "[AutoSKH] ▶ " + logMsg);
                        ScheduleResumeMaintAccounts(toResume);
                    }
                });
            }

            if (schedOut)
            {
                List<string> toStop;
                lock (_lock) { toStop = _runtimes.Where(kv => kv.Value.Running).Select(kv => kv.Key).ToList(); }
                if (toStop.Count > 0)
                {
                    foreach (var id in toStop) StopAccount(id, "Ngoài khung giờ ca");
                    AddLog("INFO", "SYSTEM", "Ngoài khung giờ ca — đã đóng " + toStop.Count + " phiên");
                }
            }
        }

        private void CheckRunningProcessesAndRam(AppSettings st, long now, int tickCount)
        {
            var deadIds = new List<string>();
            var softRestartIds = new List<string>();
            var ownedPids = new HashSet<int>();

            lock (_lock)
            {
                foreach (var kv in _runtimes)
                {
                    var rt = kv.Value;
                    if (!rt.Running || rt.Launching) continue;
                    if (rt.Pid > 0) ownedPids.Add(rt.Pid);

                    if (rt.Headless)
                    {
                        if (!_swarm.IsAccountActive(kv.Key))
                            deadIds.Add(kv.Key);
                        continue;
                    }

                    if (rt.Pid > 0 && !Win32Native.IsProcessAlive(rt.Pid))
                    {
                        deadIds.Add(kv.Key);
                        continue;
                    }
                    if (!rt.Connected && rt.StartedAt > 0 && now - rt.StartedAt > st.StartupTimeoutSec * 1000L)
                    {
                        deadIds.Add(kv.Key);
                        continue;
                    }
                    if (rt.Connected && rt.LastHeartbeat > 0 && now - rt.LastHeartbeat > 90000L)
                    {
                        deadIds.Add(kv.Key);
                        continue;
                    }

                    // Sample visible tab RAM every 3 seconds + 3-gate RAM protection
                    if (tickCount % 3 == 0 && rt.Pid > 0)
                    {
                        int ram = Win32Native.GetProcessMemoryMB(rt.Pid);
                        rt.RamMB = ram;
                        if (st.MaxTabRamMB > 0 && ram > st.MaxTabRamMB)
                        {
                            if (now - rt.LastTrimMs >= 60000)
                            {
                                rt.LastTrimMs = now;
                                Win32Native.TrimProcessMemory(rt.Pid);
                            }
                            if (rt.HighRamSinceMs == 0) rt.HighRamSinceMs = now;
                            else if (now - rt.HighRamSinceMs >= 180000 && rt.FsmState == "FARM")
                                softRestartIds.Add(kv.Key);
                        }
                        else
                        {
                            rt.HighRamSinceMs = 0;
                        }
                    }
                }
            }

            if (tickCount % 5 == 0 && ownedPids.Count > 0)
                Win32Native.CloseCrashDialogs(ownedPids);

            foreach (var id in deadIds)
            {
                StopAccount(id, "Mất kết nối / tiến trình thoát");
                RecordRestartAndCheckCircuit(id, st, now);
            }
            foreach (var id in softRestartIds)
            {
                AddLog("WARN", id, "Vượt ngưỡng RAM >3 phút lúc FARM -> restart mềm");
                StopAccount(id, "Restart mềm xả RAM");
                Thread.Sleep(500);
                StartAccount(id, false);
            }
        }

        private void RecordRestartAndCheckCircuit(string accountId, AppSettings st, long now)
        {
            bool tripped = false;
            lock (_lock)
            {
                List<long> list;
                if (!_restartTimes.TryGetValue(accountId, out list))
                {
                    list = new List<long>();
                    _restartTimes[accountId] = list;
                }
                list.RemoveAll(t => now - t > 600000L);
                list.Add(now);
                var rt = GetOrCreateRuntimeLocked(accountId);
                rt.RestartCount = list.Count;
                if (list.Count >= st.MaxRestarts10Min)
                {
                    rt.FsmState = "ERROR";
                    rt.LastError = "Circuit Breaker: khởi động lại " + list.Count + " lần/10p";
                    rt.StatusText = rt.LastError;
                    tripped = true;
                }
            }
            if (tripped)
            {
                var acc = _store.GetAccount(accountId);
                AddLog("ERROR", acc != null ? acc.Username : accountId, "Dừng tự mở lại do Circuit Breaker (" + st.MaxRestarts10Min + " lần/10p)");
            }
        }

        private void DriveAutoRotation(AppSettings st, long now)
        {
            bool autoOn, blocked;
            string mode;
            lock (_lock)
            {
                autoOn = _autoRunning;
                mode = _autoRunMode;
                blocked = _outsideSchedule || now < _nextAutoLaunchMs;
            }
            if (!autoOn || blocked) return;

            var accs = _store.GetAccounts();
            int runningCount;
            lock (_lock) { runningCount = _runtimes.Values.Count(r => r.Running); }
            if (runningCount >= st.MaxTabs) return;

            Account next = null;
            lock (_lock)
            {
                foreach (var a in accs)
                {
                    if (a.Done) continue;
                    if (_maint.IsServerInMaintenance(a.ServerId)) continue;
                    AccountRuntime rt;
                    if (_runtimes.TryGetValue(a.Id, out rt))
                    {
                        if (rt.Running) continue;
                        if (rt.FsmState == "ERROR" && rt.RestartCount >= st.MaxRestarts10Min) continue;
                    }
                    next = a;
                    break;
                }
            }
            if (next == null) return;

            int delay = _rng.Next(st.LoginDelayMinMs, Math.Max(st.LoginDelayMinMs + 100, st.LoginDelayMaxMs));
            lock (_lock) { _nextAutoLaunchMs = now + delay; }
            StartAccount(next.Id, mode == "headless");
        }
    }
}
