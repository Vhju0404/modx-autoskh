using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.Engine
{
    public class LaunchResult
    {
        public int Pid;
        public IntPtr Hwnd;
        public string Title;
    }

    public static class GameLauncher
    {
        public static string ResolveClientExe(string configuredPath)
        {
            string path = string.IsNullOrWhiteSpace(configuredPath) ? @"game\nro-client.exe" : configuredPath.Trim();
            if (Path.IsPathRooted(path) && File.Exists(path)) return path;

            string[] roots = { AppDomain.CurrentDomain.BaseDirectory, Environment.CurrentDirectory };
            foreach (var r in roots)
            {
                string c1 = Path.GetFullPath(Path.Combine(r, path));
                if (File.Exists(c1)) return c1;
                string c2 = Path.GetFullPath(Path.Combine(r, @"game\nro-client.exe"));
                if (File.Exists(c2)) return c2;
            }
            throw new FileNotFoundException("Không tìm thấy file game: " + path);
        }

        public static LaunchResult StartVisibleClient(
            DataStore store, AppSettings settings, Account acc, ServerConfig sv, FarmProfile prof,
            string proxyUri, bool hidden)
        {
            string exe = ResolveClientExe(settings.GameExePath);
            string profPath = store.RuntimeProfilePath(acc.Id);
            JsonUtil.WriteFileAtomic(profPath, prof);

            string zoneMode = string.IsNullOrEmpty(acc.ZoneMode) || acc.ZoneMode == "profile" ? prof.ZoneStrategy : acc.ZoneMode;
            int zoneId = string.IsNullOrEmpty(acc.ZoneMode) || acc.ZoneMode == "profile" ? prof.FixedZoneId : acc.ZoneId;
            string dispUser = settings.PrivacyMode ? ("Acc #" + acc.Id.Substring(Math.Max(0, acc.Id.Length - 4))) : acc.Username;
            string title = string.Format("MODX | {0} | {1}", dispUser, sv.Name);
            string eco = (hidden || prof.BlackScreenVPS) ? "blackout" : "full";
            int fps = Math.Max(10, Math.Min(60, prof.TargetFPS));
            double spd = Math.Max(1.0, Math.Min(3.0, prof.GameSpeed));

            var payload = new Dictionary<string, object>
            {
                { "accountId", acc.Id },
                { "username", acc.Username },
                { "password", acc.Password ?? "" },
                { "serverId", sv.Id },
                { "serverName", sv.Name },
                { "customHost", sv.Host },
                { "customPort", sv.Port },
                { "proxy", proxyUri ?? "" },
                { "ipcPort", settings.SocketPort },
                { "windowTitle", title },
                { "hidden", hidden },
                { "ecoMode", eco },
                { "speed", spd },
                { "fps", fps },
                { "maskCred", settings.PrivacyMode },
                { "autoRelog", true },
                { "extra", new Dictionary<string, string>
                    {
                        { "customIpc", "1" },
                        { "profileFile", profPath },
                        { "mapId", acc.MapId.ToString() },
                        { "zoneMode", zoneMode },
                        { "zoneId", zoneId.ToString() },
                        { "cx", acc.CoordX.ToString() },
                        { "cy", acc.CoordY.ToString() },
                        { "titleExpiry", acc.TitleExpiryMs.ToString() }
                    }
                }
            };
            string json = JsonUtil.SerializeDynamic(payload);

            int winW = Math.Max(240, settings.WindowWidth);
            int winH = Math.Max(160, settings.WindowHeight);
            string args = string.Format("--stdin-launch --size {0}x{1}{2}", winW, winH, hidden ? " --hidden" : "");

            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = args,
                WorkingDirectory = Path.GetDirectoryName(exe),
                UseShellExecute = false,
                CreateNoWindow = hidden,
                RedirectStandardInput = true
            };
            var proc = Process.Start(psi);
            Win32Native.AttachChildProcess(proc);

            using (var sw = new StreamWriter(proc.StandardInput.BaseStream, JsonUtil.Utf8NoBom))
            {
                sw.WriteLine(json);
                sw.Flush();
            }

            IntPtr hwnd = IntPtr.Zero;
            if (!hidden)
            {
                for (int i = 0; i < 20; i++)
                {
                    hwnd = Win32Native.FindMainWindowByPid(proc.Id);
                    if (hwnd != IntPtr.Zero) { Win32Native.SetTitle(hwnd, title); break; }
                    Thread.Sleep(150);
                }
            }
            return new LaunchResult { Pid = proc.Id, Hwnd = hwnd, Title = title };
        }
    }
}
