using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.Engine
{
    public sealed class SwarmDaemon : IDisposable
    {
        private readonly object _lock = new object();
        private readonly Action<string, string> _onExit;
        private readonly Action<string> _onError;
        private Process _proc;
        private StreamWriter _stdin;
        private int _pid;
        private bool _running;
        private readonly HashSet<string> _active = new HashSet<string>();
        private ManualResetEventSlim _readyEv = new ManualResetEventSlim(false);

        public SwarmDaemon(Action<string, string> onAccountExit, Action<string> onError = null)
        {
            _onExit = onAccountExit;
            _onError = onError;
        }

        public static void ResolvePaths(string gameExePath, out string swarmExe, out string resDir)
        {
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string dir = Path.GetDirectoryName(gameExePath ?? @"game\nro-client.exe");
            if (string.IsNullOrEmpty(dir)) dir = "game";
            string fullDir = Path.IsPathRooted(dir) ? dir : Path.GetFullPath(Path.Combine(baseDir, dir));
            if (!File.Exists(Path.Combine(fullDir, "nro-swarm.exe")))
            {
                string cwdDir = Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, dir));
                if (File.Exists(Path.Combine(cwdDir, "nro-swarm.exe"))) fullDir = cwdDir;
            }
            swarmExe = Path.Combine(fullDir, "nro-swarm.exe");
            resDir = Path.Combine(fullDir, "assets", "files", "res");
        }

        public static bool IsAvailable(string gameExePath)
        {
            string exe, res;
            ResolvePaths(gameExePath, out exe, out res);
            return File.Exists(exe);
        }

        public int Pid { get { lock (_lock) { return _running ? _pid : 0; } } }
        public int ActiveCount { get { lock (_lock) { return _running ? _active.Count : 0; } } }
        public bool IsAccountActive(string id) { lock (_lock) { return _running && _active.Contains(id); } }

        private void EnsureStartedLocked(string gameExePath)
        {
            if (_running && _pid > 0 && Win32Native.IsProcessAlive(_pid)) return;
            string exe, resDir;
            ResolvePaths(gameExePath, out exe, out resDir);
            if (!File.Exists(exe)) throw new FileNotFoundException("Không tìm thấy " + exe);

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = "--daemon --assets \"" + resDir + "\"",
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = JsonUtil.Utf8NoBom
            };
            var proc = Process.Start(psi);
            Win32Native.AttachChildProcess(proc);

            _proc = proc;
            _stdin = new StreamWriter(proc.StandardInput.BaseStream, JsonUtil.Utf8NoBom) { AutoFlush = true };
            _pid = proc.Id;
            _running = true;
            _active.Clear();
            _readyEv = new ManualResetEventSlim(false);
            var ready = _readyEv;

            var t = new Thread(() => ReadLoop(proc, ready)) { IsBackground = true, Name = "SwarmDaemonRead" };
            t.Start();
        }

        private void ReadLoop(Process proc, ManualResetEventSlim ready)
        {
            try
            {
                string line;
                while ((line = proc.StandardOutput.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var ev = JsonUtil.DeserializeDict(line);
                    if (ev == null) continue;
                    string kind = JsonUtil.GetStr(ev, "ev");
                    if (kind == "ready")
                    {
                        ready.Set();
                    }
                    else if (kind == "stopped")
                    {
                        string id = JsonUtil.GetStr(ev, "account_id");
                        string reason = JsonUtil.GetStr(ev, "reason");
                        bool was;
                        lock (_lock) { was = _active.Remove(id); }
                        if (was && _onExit != null) _onExit(id, reason);
                    }
                    else if (kind == "error")
                    {
                        string id = JsonUtil.GetStr(ev, "account_id");
                        string reason = JsonUtil.GetStr(ev, "reason");
                        if (_onError != null && !string.IsNullOrEmpty(reason)) _onError(reason);
                        if (!string.IsNullOrEmpty(id))
                        {
                            bool was;
                            lock (_lock) { was = _active.Remove(id); }
                            if (was && _onExit != null) _onExit(id, reason);
                        }
                    }
                }
            }
            catch { }
            finally
            {
                ready.Set();
                try { proc.WaitForExit(1000); } catch { }
                List<string> orphaned = null;
                lock (_lock)
                {
                    if (_proc == proc)
                    {
                        orphaned = new List<string>(_active);
                        _active.Clear();
                        _running = false;
                        _pid = 0;
                        _proc = null;
                        _stdin = null;
                    }
                }
                if (orphaned != null && _onExit != null)
                {
                    foreach (var id in orphaned) _onExit(id, "swarm daemon exited");
                }
            }
        }

        public int StartAccount(string gameExePath, Account acc, ServerConfig sv, FarmProfile prof, string proxyUri, int hubPort)
        {
            ManualResetEventSlim ready;
            lock (_lock)
            {
                EnsureStartedLocked(gameExePath);
                ready = _readyEv;
            }
            ready.Wait(4000);

            string zoneMode = string.IsNullOrEmpty(acc.ZoneMode) || acc.ZoneMode == "profile" ? prof.ZoneStrategy : acc.ZoneMode;
            int zoneId = string.IsNullOrEmpty(acc.ZoneMode) || acc.ZoneMode == "profile" ? prof.FixedZoneId : acc.ZoneId;
            var profDict = JsonUtil.DeserializeDict(JsonUtil.Serialize(prof));

            var req = new Dictionary<string, object>
            {
                { "op", "start" },
                { "account_id", acc.Id },
                { "username", acc.Username },
                { "password", acc.Password ?? "" },
                { "host", sv.Host },
                { "port", sv.Port },
                { "proxy", proxyUri ?? "" },
                { "hub_port", hubPort },
                { "map_id", acc.MapId },
                { "zone_mode", zoneMode },
                { "zone_id", zoneId },
                { "coord_x", acc.CoordX },
                { "coord_y", acc.CoordY },
                { "title_expiry_ms", acc.TitleExpiryMs },
                { "profile", profDict }
            };
            string json = JsonUtil.SerializeDynamic(req);

            lock (_lock)
            {
                if (!_running || _stdin == null) throw new InvalidOperationException("Swarm daemon chưa sẵn sàng");
                _stdin.WriteLine(json);
                _active.Add(acc.Id);
                return _pid;
            }
        }

        public void StopAccount(string accountId)
        {
            string json = JsonUtil.SerializeDynamic(new Dictionary<string, object> { { "op", "stop" }, { "account_id", accountId } });
            lock (_lock)
            {
                _active.Remove(accountId);
                if (_running && _stdin != null)
                {
                    try { _stdin.WriteLine(json); } catch { }
                }
            }
        }

        public void Dispose()
        {
            StreamWriter stdin;
            int pid;
            lock (_lock)
            {
                stdin = _stdin;
                pid = _pid;
                _active.Clear();
                _running = false;
                _stdin = null;
                _proc = null;
                _pid = 0;
            }
            if (stdin != null)
            {
                try { stdin.WriteLine("{\"op\":\"shutdown\"}"); stdin.Close(); } catch { }
            }
            if (pid > 0)
            {
                for (int w = 0; w < 600 && Win32Native.IsProcessAlive(pid); w += 50) Thread.Sleep(50);
                if (Win32Native.IsProcessAlive(pid)) Win32Native.KillProcess(pid);
            }
        }
    }
}
