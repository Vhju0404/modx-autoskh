using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.Engine
{
    public class FleetSummary
    {
        public bool AutoRunning;
        public string AutoRunMode = "";
        public int SwarmActive;
        public double SwarmRamMB;
        public bool InMaintenance;
        public bool HasMaintBanner;
        public int MaintQueuedCount;
        public bool OutsideSchedule;
        public string MaintReason = "";
        public int TotalAccounts;
        public int RunningTabs;
        public int MaxTabs;
        public int DoneAccounts;
        public int WarningAccounts;
        public int TotalSKH;
        public int TotalStars;
        public int CompleteSets;
        public int LiveProxies;
        public int TotalProxies;
        public int QltkRamMB;
    }

    public sealed partial class FleetManager : IDisposable
    {
        private readonly object _lock = new object();
        private readonly DataStore _store;
        private readonly SocketHub _hub;
        private readonly SwarmDaemon _swarm;
        private readonly Dictionary<string, AccountRuntime> _runtimes = new Dictionary<string, AccountRuntime>();
        private readonly Dictionary<string, HashSet<string>> _knownLootKeys = new Dictionary<string, HashSet<string>>();
        private readonly Dictionary<string, List<long>> _restartTimes = new Dictionary<string, List<long>>();
        private readonly Dictionary<string, string> _pendingCaptchaSamples = new Dictionary<string, string>();
        private readonly List<LogEntry> _logs = new List<LogEntry>();
        private readonly Random _rng = new Random();
        private readonly MaintenanceGuard _maint = new MaintenanceGuard();

        private volatile bool _disposed;
        private bool _autoRunning;
        private string _autoRunMode = "headless";
        private bool _outsideSchedule;
        private string _schedReason = "";
        private long _nextAutoLaunchMs;
        private Thread _supervisorThread;

        public DataStore Store { get { return _store; } }
        public SocketHub Hub { get { return _hub; } }
        public bool AutoRunning { get { lock (_lock) { return _autoRunning; } } }

        public FleetManager(DataStore store)
        {
            _store = store;
            var st = _store.GetSettings();
            _hub = new SocketHub(st.SocketPort)
            {
                ValidateHello = ValidateHello,
                OnHello = OnHello,
                OnTelemetry = OnTelemetry,
                OnEvent = OnEvent,
                OnCaptcha = OnCaptcha,
                OnDisconnect = OnDisconnect
            };
            _swarm = new SwarmDaemon(OnSwarmAccountExited, msg => AddLog("ERROR", "SWARM", msg));
        }

        public void Start()
        {
            _hub.Start();
            _supervisorThread = new Thread(SupervisorLoop) { IsBackground = true, Name = "SkhSupervisor" };
            _supervisorThread.Start();
            AddLog("INFO", "SYSTEM", "Khởi động Socket Hub 127.0.0.1:" + _hub.Port + " (Native C# QLTK v" + BrandSig.AppVersion + ")");
        }

        public void AddLog(string level, string account, string message)
        {
            var vn = TimeUtil.NowVietnam();
            var entry = new LogEntry
            {
                Time = vn.ToString("HH:mm:ss"),
                Level = level ?? "INFO",
                Account = account ?? "",
                Message = message ?? "",
                Timestamp = TimeUtil.NowUnixMs()
            };
            lock (_lock)
            {
                _logs.Insert(0, entry);
                if (_logs.Count > 600) _logs.RemoveRange(600, _logs.Count - 600);
            }
        }

        public List<LogEntry> GetLogs(int max = 300)
        {
            lock (_lock) { return _logs.Take(max).ToList(); }
        }

        public void ClearLogs()
        {
            lock (_lock) { _logs.Clear(); }
        }

        public List<AccountRowView> GetRows()
        {
            var accs = _store.GetAccounts();
            var svs = _store.GetServers().ToDictionary(s => s.Id, s => s.Name, StringComparer.OrdinalIgnoreCase);
            var profs = _store.GetProfiles().ToDictionary(p => p.Id, p => p.Name);
            var proxies = _store.GetProxies().ToDictionary(p => p.Id, p => p);

            var rows = new List<AccountRowView>(accs.Count);
            lock (_lock)
            {
                foreach (var a in accs)
                {
                    AccountRuntime rt;
                    if (!_runtimes.TryGetValue(a.Id, out rt))
                    {
                        rt = new AccountRuntime { AccountId = a.Id, FsmState = a.Done ? "DONE" : "IDLE", StatusText = a.Done ? (a.DoneReason ?? "Đã xong") : "Sẵn sàng" };
                    }
                    else
                    {
                        rt = CloneRuntime(rt);
                    }
                    string pxLabel = "Tự động", pxStatus = "unknown";
                    if (string.Equals(a.ProxyId, "home", StringComparison.OrdinalIgnoreCase)) { pxLabel = "Mạng nhà"; pxStatus = "live"; }
                    else if (string.Equals(a.ProxyId, "custom", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(a.CustomProxy))
                    { pxLabel = MaskProxy(a.CustomProxy); pxStatus = "live"; }
                    else if (proxies.ContainsKey(a.ProxyId))
                    {
                        var px = proxies[a.ProxyId];
                        pxLabel = px.Host + ":" + px.Port;
                        pxStatus = px.Status;
                    }
                    rows.Add(new AccountRowView
                    {
                        Account = a,
                        Runtime = rt,
                        ServerName = svs.ContainsKey(a.ServerId) ? svs[a.ServerId] : a.ServerId,
                        ProfileName = profs.ContainsKey(a.ProfileId) ? profs[a.ProfileId] : a.ProfileId,
                        ProxyLabel = pxLabel,
                        ProxyStatus = pxStatus
                    });
                }
            }
            return rows;
        }

        public FleetSummary GetSummary(List<AccountRowView> rows = null)
        {
            if (rows == null) rows = GetRows();
            var st = _store.GetSettings();
            var proxies = _store.GetProxies();
            var report = LootAnalyzer.BuildReport(rows);
            int swarmPid = _swarm.Pid;
            double swarmRam = swarmPid > 0 ? Win32Native.GetProcessMemoryKB(swarmPid) / 1024.0 : 0;
            int selfRam = Win32Native.GetProcessMemoryMB(System.Diagnostics.Process.GetCurrentProcess().Id);

            long now = TimeUtil.NowUnixMs();
            lock (_lock)
            {
                bool inMaint = _maint.HasAnyActiveMaintenance();
                bool hasBanner = _maint.HasAnyBanner(now);
                string mBanner = _maint.BuildBannerText(now);
                string combined = !string.IsNullOrEmpty(mBanner) ? mBanner : _schedReason;
                return new FleetSummary
                {
                    AutoRunning = _autoRunning,
                    AutoRunMode = _autoRunMode,
                    SwarmActive = _swarm.ActiveCount,
                    SwarmRamMB = swarmRam,
                    InMaintenance = inMaint,
                    HasMaintBanner = hasBanner,
                    MaintQueuedCount = _maint.QueuedAccountCount(),
                    OutsideSchedule = _outsideSchedule,
                    MaintReason = combined,
                    TotalAccounts = rows.Count,
                    RunningTabs = rows.Count(r => r.Runtime.Running),
                    MaxTabs = st.MaxTabs,
                    DoneAccounts = rows.Count(r => r.Account.Done),
                    WarningAccounts = rows.Count(r => r.Runtime.FsmState == "ERROR" || !string.IsNullOrEmpty(r.Runtime.LastError)),
                    TotalSKH = report.TotalSKH,
                    TotalStars = report.TotalStars,
                    CompleteSets = report.TotalCompleteSets,
                    LiveProxies = proxies.Count(p => p.Status == "live"),
                    TotalProxies = proxies.Count,
                    QltkRamMB = selfRam
                };
            }
        }

        public void StartAutoRun(string mode)
        {
            lock (_lock)
            {
                _autoRunning = true;
                _autoRunMode = string.Equals(mode, "visible", StringComparison.OrdinalIgnoreCase) ? "visible" : "headless";
                _nextAutoLaunchMs = 0;
                _restartTimes.Clear();
                foreach (var rt in _runtimes.Values)
                {
                    if (!rt.Running && rt.FsmState == "ERROR" && rt.RestartCount > 0)
                    {
                        rt.RestartCount = 0;
                        rt.FsmState = "IDLE";
                        rt.LastError = "";
                        rt.StatusText = "Sẵn sàng";
                    }
                }
            }
            AddLog("INFO", "SYSTEM", "Bật Tự động xoay vòng (" + (_autoRunMode == "headless" ? "Treo Ẩn Swarm" : "Hiện Cửa sổ") + ")");
        }

        public void StopAutoRun()
        {
            lock (_lock) { _autoRunning = false; }
            AddLog("INFO", "SYSTEM", "Đã tắt chế độ Tự động xoay vòng");
        }

        public void StartAccount(string accountId, bool? forceHeadless = null)
        {
            var acc = _store.GetAccount(accountId);
            if (acc == null) return;
            var sv = _store.GetServer(acc.ServerId);
            var prof = _store.GetProfile(acc.ProfileId);
            var st = _store.GetSettings();

            bool headless = forceHeadless.HasValue ? forceHeadless.Value : prof.HeadlessMode;
            string maintBlockReason = "";
            bool queuedMaint = false;
            lock (_lock)
            {
                AccountRuntime existing;
                if (_runtimes.TryGetValue(accountId, out existing) && existing.Running) return;
                if (_maint.IsServerInMaintenance(acc.ServerId))
                {
                    maintBlockReason = _maint.GetBlockReasonForServer(acc.ServerId);
                    var rt = GetOrCreateRuntimeLocked(accountId);
                    if (st.MaintLoginOnMaint)
                    {
                        _maint.QueueAccount(accountId, acc.ServerId, sv != null ? sv.Name : acc.ServerId, sv != null ? sv.Host : "", sv != null ? sv.Port : 14445, headless);
                        rt.FsmState = "MAINT";
                        rt.StatusText = "🌙 Đang bảo trì — tự đăng nhập khi server mở";
                        rt.Headless = headless;
                        queuedMaint = true;
                    }
                    else
                    {
                        rt.FsmState = "MAINT";
                        rt.StatusText = "⏸ Server đang bảo trì (bấm 'Vào lại ngay' để thử)";
                    }
                }
            }
            if (!string.IsNullOrEmpty(maintBlockReason))
            {
                AddLog("INFO", acc.Username, queuedMaint
                    ? "Đã xếp hàng tự đăng nhập khi hết bảo trì (" + maintBlockReason + ")"
                    : "Tạm hoãn vì server đang bảo trì (" + maintBlockReason + ")");
                return;
            }

            string proxyUri, proxyLabel, proxyErr;
            if (!ResolveProxyForAccount(acc, st, out proxyUri, out proxyLabel, out proxyErr))
            {
                SetRuntimeError(accountId, proxyErr);
                AddLog("WARN", acc.Username, proxyErr);
                return;
            }

            // Reserve DesiredRun & Launching BEFORE spawning child so an early IPC `hello`
            // (during FindMainWindowByPid or Swarm startup) is NEVER rejected with `exit`!
            bool useHeadless = headless && SwarmDaemon.IsAvailable(st.GameExePath);
            long myGen;
            long startNow = TimeUtil.NowUnixMs();
            lock (_lock)
            {
                AccountRuntime cur;
                if (_runtimes.TryGetValue(accountId, out cur) && cur.Running) return;
                if (_maint.IsServerInMaintenance(acc.ServerId)) return;
                var rt = GetOrCreateRuntimeLocked(accountId);
                rt.DesiredRun = true;
                rt.Launching = true;
                rt.SessionGen++;
                myGen = rt.SessionGen;
                rt.Running = true;
                rt.Connected = false;
                rt.Paused = false;
                rt.Pid = 0;
                rt.Hwnd = IntPtr.Zero;
                rt.Headless = useHeadless;
                rt.ActiveProxy = proxyLabel;
                rt.FsmState = "LOGIN";
                rt.StatusText = useHeadless ? "Đang khởi chạy Swarm Ẩn..." : "Đang mở cửa sổ game...";
                rt.StartedAt = startNow;
                rt.LastHeartbeat = startNow;
                rt.LastError = "";
                rt.HighRamSinceMs = 0;
            }

            try
            {
                int pid;
                IntPtr hwnd = IntPtr.Zero;
                if (useHeadless)
                {
                    pid = _swarm.StartAccount(st.GameExePath, acc, sv, prof, proxyUri, _hub.Port);
                }
                else
                {
                    var res = GameLauncher.StartVisibleClient(_store, st, acc, sv, prof, proxyUri, false);
                    pid = res.Pid;
                    hwnd = res.Hwnd;
                }

                long now = TimeUtil.NowUnixMs();
                bool cancelledMidLaunch = false;
                lock (_lock)
                {
                    var rt = GetOrCreateRuntimeLocked(accountId);
                    if (!rt.DesiredRun || rt.SessionGen != myGen)
                    {
                        cancelledMidLaunch = true;
                    }
                    else
                    {
                        rt.Launching = false;
                        rt.Running = true;
                        rt.Pid = pid;
                        rt.Hwnd = hwnd;
                        rt.Headless = useHeadless;
                        rt.StartedAt = now;
                        rt.LastHeartbeat = now;
                    }
                }
                if (cancelledMidLaunch)
                {
                    if (useHeadless) _swarm.StopAccount(accountId);
                    else if (pid > 0) Win32Native.KillProcess(pid);
                    return;
                }
                AddLog("INFO", acc.Username, (useHeadless ? "Mở Treo Ẩn (Swarm)" : "Mở Hiện") + " · " + sv.Name + " · Proxy: " + proxyLabel);
                if (!useHeadless && st.AutoArrangeGrid) ArrangeWindows();
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    var rt = GetOrCreateRuntimeLocked(accountId);
                    if (rt.SessionGen == myGen)
                    {
                        rt.Launching = false;
                        rt.Running = false;
                        rt.DesiredRun = false;
                        rt.Pid = 0;
                        rt.Hwnd = IntPtr.Zero;
                        rt.FsmState = "ERROR";
                        rt.StatusText = ex.Message;
                        rt.LastError = ex.Message;
                    }
                }
                AddLog("ERROR", acc.Username, "Lỗi mở game: " + ex.Message);
            }
        }

        public void StopAccount(string accountId, string reason = "Người dùng dừng", string finalFsmState = "IDLE", bool keepMaintQueue = false)
        {
            int pid = 0;
            bool wasHeadless = false;
            lock (_lock)
            {
                if (!keepMaintQueue) _maint.RemoveAccount(accountId);
                AccountRuntime rt;
                if (_runtimes.TryGetValue(accountId, out rt))
                {
                    pid = rt.Pid;
                    wasHeadless = rt.Headless;
                    rt.DesiredRun = false;
                    rt.Launching = false;
                    rt.SessionGen++;
                    rt.Running = false;
                    rt.Connected = false;
                    rt.Pid = 0;
                    rt.Hwnd = IntPtr.Zero;
                    rt.FsmState = string.IsNullOrEmpty(finalFsmState) ? "IDLE" : finalFsmState;
                    rt.StatusText = reason;
                    rt.RamMB = 0;
                }
            }
            _hub.SendTo(accountId, "exit", null);
            _hub.Disconnect(accountId);
            if (wasHeadless)
            {
                _swarm.StopAccount(accountId);
            }
            else if (pid > 0)
            {
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    for (int i = 0; i < 8 && Win32Native.IsProcessAlive(pid); i++) Thread.Sleep(100);
                    if (Win32Native.IsProcessAlive(pid)) Win32Native.KillProcess(pid);
                });
            }
        }

        public void ForceResumeMaintenanceNow()
        {
            List<MaintResumeItem> toResume;
            lock (_lock)
            {
                toResume = _maint.ForceResumeAll();
            }
            AddLog("INFO", "SYSTEM", "Người dùng bấm [Vào lại ngay] — giải phóng bảo trì & mở lại " + toResume.Count + " acc");
            ScheduleResumeMaintAccounts(toResume);
        }

        private void ScheduleResumeMaintAccounts(List<MaintResumeItem> items)
        {
            if (items == null || items.Count == 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                foreach (var it in items)
                {
                    if (_disposed) break;
                    var acc = _store.GetAccount(it.AccountId);
                    if (acc == null || acc.Done) continue;
                    StartAccount(it.AccountId, it.Headless);
                    Thread.Sleep(350);
                }
            });
        }

        public void StopAll(string reason = "Dừng tất cả")
        {
            List<string> ids;
            lock (_lock)
            {
                _autoRunning = false;
                _restartTimes.Clear();
                _maint.ForceResumeAll();
                ids = _runtimes.Where(kv => kv.Value.Running || kv.Value.FsmState == "MAINT").Select(kv => kv.Key).ToList();
            }
            foreach (var id in ids) StopAccount(id, reason);
            AddLog("INFO", "SYSTEM", reason + " (" + ids.Count + " phiên)");
        }

        public bool SendCommand(string accountId, string cmd, object data = null)
        {
            if (cmd == "trim_memory")
            {
                int pid = 0;
                lock (_lock) { AccountRuntime rt; if (_runtimes.TryGetValue(accountId, out rt)) pid = rt.Pid; }
                if (pid > 0) Win32Native.TrimProcessMemory(pid);
            }
            return _hub.SendTo(accountId, cmd, data);
        }

        public void BroadcastProfile(FarmProfile prof)
        {
            var accs = _store.GetAccounts().Where(a => a.ProfileId == prof.Id).ToList();
            int pushed = 0;
            foreach (var a in accs)
            {
                try { JsonUtil.WriteFileAtomic(_store.RuntimeProfilePath(a.Id), prof); } catch { }
                if (_hub.SendRawProfile(a.Id, prof)) pushed++;
            }
            AddLog("INFO", "SYSTEM", "Lưu Profile [" + prof.Name + "] & đẩy live tới " + pushed + " tab");
        }

        public void PushAccountUpdate(Account acc)
        {
            var data = new Dictionary<string, object>
            {
                { "map_id", acc.MapId },
                { "zone_mode", acc.ZoneMode },
                { "zone_id", acc.ZoneId },
                { "coord_x", acc.CoordX },
                { "coord_y", acc.CoordY }
            };
            _hub.SendTo(acc.Id, "account_update", data);
        }

        public void BroadcastPrivacy(bool enabled)
        {
            _hub.Broadcast("set_privacy", new Dictionary<string, object> { { "enabled", enabled } });
        }

        public void ArrangeWindows()
        {
            var st = _store.GetSettings();
            var hwnds = new List<IntPtr>();
            lock (_lock)
            {
                foreach (var rt in _runtimes.Values)
                {
                    if (!rt.Running || rt.Headless || rt.Pid <= 0) continue;
                    if (rt.Hwnd == IntPtr.Zero) rt.Hwnd = Win32Native.FindMainWindowByPid(rt.Pid);
                    if (rt.Hwnd != IntPtr.Zero) hwnds.Add(rt.Hwnd);
                }
            }
            Win32Native.ArrangeGrid(hwnds, st.WindowWidth, st.WindowHeight);
        }

        public void FocusAccountWindow(string accountId)
        {
            IntPtr hwnd = IntPtr.Zero;
            lock (_lock)
            {
                AccountRuntime rt;
                if (_runtimes.TryGetValue(accountId, out rt) && rt.Running && !rt.Headless && rt.Pid > 0)
                {
                    if (rt.Hwnd == IntPtr.Zero) rt.Hwnd = Win32Native.FindMainWindowByPid(rt.Pid);
                    hwnd = rt.Hwnd;
                }
            }
            if (hwnd != IntPtr.Zero) Win32Native.FocusWindow(hwnd);
        }

        private bool ResolveProxyForAccount(Account acc, AppSettings st, out string uri, out string label, out string err)
        {
            uri = ""; label = "Mạng nhà"; err = "";
            if (string.Equals(acc.ProxyId, "home", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(acc.ProxyId, "custom", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(acc.CustomProxy))
            {
                uri = ProxyUtil.FormatProxyUriFromRaw(acc.CustomProxy);
                label = MaskProxy(acc.CustomProxy);
                return true;
            }
            var proxies = _store.GetProxies();
            if (!string.Equals(acc.ProxyId, "auto", StringComparison.OrdinalIgnoreCase))
            {
                var found = proxies.FirstOrDefault(p => p.Id == acc.ProxyId);
                if (found != null)
                {
                    if (found.Status == "die") { err = "Proxy gán riêng đang DIE: " + found.Host + ":" + found.Port; return false; }
                    uri = ProxyUtil.FormatProxyUri(found);
                    label = found.Host + ":" + found.Port;
                    return true;
                }
            }
            var candidates = proxies.Where(p => p.Status != "die").ToList();
            if (candidates.Count == 0) return true; // No proxy pool configured -> direct home IP

            var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            lock (_lock)
            {
                foreach (var rt in _runtimes.Values)
                {
                    if (rt.Running && !string.IsNullOrEmpty(rt.ActiveProxy))
                        used[rt.ActiveProxy] = used.ContainsKey(rt.ActiveProxy) ? used[rt.ActiveProxy] + 1 : 1;
                }
            }
            var best = candidates
                .Select(p => new { P = p, Key = p.Host + ":" + p.Port, Cnt = used.ContainsKey(p.Host + ":" + p.Port) ? used[p.Host + ":" + p.Port] : 0 })
                .Where(x => x.Cnt < st.MaxAccPerProxy)
                .OrderBy(x => x.P.Status == "live" ? 0 : 1)
                .ThenBy(x => x.Cnt)
                .FirstOrDefault();

            if (best == null)
            {
                err = "Hết slot Proxy trống (giới hạn " + st.MaxAccPerProxy + " acc/proxy)";
                return false;
            }
            uri = ProxyUtil.FormatProxyUri(best.P);
            label = best.Key;
            return true;
        }

        private AccountRuntime GetOrCreateRuntimeLocked(string accountId)
        {
            AccountRuntime rt;
            if (!_runtimes.TryGetValue(accountId, out rt))
            {
                rt = new AccountRuntime { AccountId = accountId };
                _runtimes[accountId] = rt;
            }
            return rt;
        }

        private void SetRuntimeError(string accountId, string msg)
        {
            lock (_lock)
            {
                var rt = GetOrCreateRuntimeLocked(accountId);
                rt.FsmState = "ERROR";
                rt.StatusText = msg;
                rt.LastError = msg;
            }
        }

        private static string MaskProxy(string raw)
        {
            ProxyItem px; bool exp; string err;
            if (ProxyUtil.TryParseLine(raw, "http", out px, out exp, out err)) return px.Host + ":" + px.Port;
            return raw.Length > 26 ? raw.Substring(0, 26) + "..." : raw;
        }

        private static AccountRuntime CloneRuntime(AccountRuntime s)
        {
            var c = new AccountRuntime { AccountId = s.AccountId, Running = s.Running, Connected = s.Connected, Paused = s.Paused, Pid = s.Pid, Hwnd = s.Hwnd, CharName = s.CharName, Planet = s.Planet, Gender = s.Gender, MapId = s.MapId, MapName = s.MapName, ZoneId = s.ZoneId, ZonePlayers = s.ZonePlayers, ZoneMax = s.ZoneMax, CX = s.CX, CY = s.CY, InPrivateMap = s.InPrivateMap, TicketRemain = s.TicketRemain, LastExpSec = s.LastExpSec, HitsPerMin = s.HitsPerMin, TotalHits = s.TotalHits, TargetMob = s.TargetMob, ActiveSkill = s.ActiveSkill, HP = s.HP, HPMax = s.HPMax, MP = s.MP, MPMax = s.MPMax, Power = s.Power, Gold = s.Gold, Gem = s.Gem, GemLock = s.GemLock, TDLTMinutes = s.TDLTMinutes, HasTDLTActive = s.HasTDLTActive, HasLuckyGrass = s.HasLuckyGrass, IsNewMember = s.IsNewMember, MamRemain = s.MamRemain, LuckPercent = s.LuckPercent, LuckDetail = s.LuckDetail, TitleName = s.TitleName, TitleRemain = s.TitleRemain, TitleExpiryMs = s.TitleExpiryMs, BagUsed = s.BagUsed, BagMax = s.BagMax, BoxUsed = s.BoxUsed, BoxMax = s.BoxMax, FsmState = s.FsmState, StatusText = s.StatusText, ActiveProxy = s.ActiveProxy, BlackScreen = s.BlackScreen, Headless = s.Headless, SKHCount = s.SKHCount, StarCount = s.StarCount, StartedAt = s.StartedAt, LastHeartbeat = s.LastHeartbeat, RestartCount = s.RestartCount, RamMB = s.RamMB, LastError = s.LastError, DesiredRun = s.DesiredRun, SessionGen = s.SessionGen, Loot = new List<LootItem>(s.Loot), RecentEvents = new List<string>(s.RecentEvents) };
            return c;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            StopAll("Đóng QLTK");
            _swarm.Dispose();
            _hub.Dispose();
        }
    }
}
