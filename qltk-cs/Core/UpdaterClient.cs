using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;

namespace ModX.AutoSkh.Core
{
    public sealed class UpdateCheckResult
    {
        public bool Ok;
        public bool HasUpdate;
        public string CurrentVersion = BrandSig.AppVersion;
        public string LatestVersion = "";
        public string DownloadUrl = "";
        public string Error = "";
    }

    /// <summary>
    /// Win Server 2012 R2+ TLS 1.2 update checker & pure Rust `update.exe` launcher for MOD X Auto Up SKH.
    /// </summary>
    public static class UpdaterClient
    {
        public const string PortalOrigin = "https://antibug.online";
        public const string PortalBootstrapUrl = "https://antibug.online/api/bootstrap";
        public const string GithubReleasesUrl = "https://api.github.com/repos/Vhju0404/modx-autoskh/releases?per_page=10";
        private const string BrowserUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

        static UpdaterClient()
        {
            try
            {
                // Enable TLS 1.2 (3072) + TLS 1.1 (768) + TLS 1.0 on .NET 4.x / Win 2012 R2
                ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
            }
            catch { }
        }

        public static bool TryParseSemver(string raw, out int maj, out int min, out int pat, out bool stable)
        {
            maj = 0; min = 0; pat = 0; stable = true;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim();
            if (s.StartsWith("v", StringComparison.OrdinalIgnoreCase)) s = s.Substring(1);
            int dash = s.IndexOf('-');
            if (dash >= 0) { stable = false; s = s.Substring(0, dash); }
            int sp = s.IndexOfAny(new[] { ' ', '+' });
            if (sp >= 0) s = s.Substring(0, sp);
            var parts = s.Split('.');
            if (parts.Length < 1 || !int.TryParse(parts[0], out maj)) return false;
            if (parts.Length >= 2 && !int.TryParse(parts[1], out min)) return false;
            if (parts.Length >= 3 && !int.TryParse(parts[2], out pat)) return false;
            return true;
        }

        public static int CompareSemver(string a, string b)
        {
            int a1, a2, a3, b1, b2, b3; bool as1, bs1;
            bool okA = TryParseSemver(a, out a1, out a2, out a3, out as1);
            bool okB = TryParseSemver(b, out b1, out b2, out b3, out bs1);
            if (!okA && !okB) return 0;
            if (!okA) return -1;
            if (!okB) return 1;
            if (a1 != b1) return a1.CompareTo(b1);
            if (a2 != b2) return a2.CompareTo(b2);
            if (a3 != b3) return a3.CompareTo(b3);
            return as1 == bs1 ? 0 : (as1 ? 1 : -1);
        }

        public static bool TryParsePortalBootstrap(string json, out string latestTag, out string downloadUrl)
        {
            latestTag = ""; downloadUrl = "";
            try
            {
                var root = JsonUtil.DeserializeDict(json);
                if (root == null) return false;
                var tools = JsonUtil.GetArr(root, "tools");
                if (tools == null) return false;
                Dictionary<string, object> tool = null;
                foreach (var item in tools)
                {
                    var d = item as Dictionary<string, object>;
                    if (d != null && string.Equals(JsonUtil.GetStr(d, "id"), "auto-skh", StringComparison.OrdinalIgnoreCase))
                    {
                        tool = d;
                        break;
                    }
                }
                if (tool == null) return false;

                string bestTag = "";
                string bestUrl = "";
                Action<string, string> consider = (tag, url) =>
                {
                    int m1, m2, m3; bool st;
                    if (!TryParseSemver(tag, out m1, out m2, out m3, out st)) return;
                    if (m1 < 2 || (m1 == 2 && m2 < 6)) return; // Pure Rust track >= v2.6.0
                    string abs = NormalizeHttps(url);
                    if (string.IsNullOrEmpty(abs)) return;
                    if (string.IsNullOrEmpty(bestTag) || CompareSemver(tag, bestTag) > 0)
                    {
                        bestTag = tag.Trim();
                        bestUrl = abs;
                    }
                };

                string lat = JsonUtil.GetStr(tool, "latestVersion");
                var latAsset = tool.ContainsKey("latestAsset") ? tool["latestAsset"] as Dictionary<string, object> : null;
                consider(lat, latAsset != null ? JsonUtil.GetStr(latAsset, "downloadUrl") : PortalOrigin + "/dl/auto-skh");

                var rels = JsonUtil.GetArr(tool, "releases");
                if (rels != null)
                {
                    foreach (var rObj in rels)
                    {
                        var r = rObj as Dictionary<string, object>;
                        if (r == null) continue;
                        var a = r.ContainsKey("asset") ? r["asset"] as Dictionary<string, object> : null;
                        consider(JsonUtil.GetStr(r, "tag"), a != null ? JsonUtil.GetStr(a, "downloadUrl") : "");
                    }
                }

                if (!string.IsNullOrEmpty(bestTag))
                {
                    latestTag = bestTag;
                    downloadUrl = bestUrl;
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static bool TryParseGithubReleases(string json, out string latestTag, out string downloadUrl)
        {
            latestTag = ""; downloadUrl = "";
            try
            {
                var arr = JsonUtil.DeserializeObject(json) as object[];
                if (arr == null) return false;
                string bestTag = "";
                string bestUrl = "";
                foreach (var rObj in arr)
                {
                    var r = rObj as Dictionary<string, object>;
                    if (r == null || JsonUtil.GetBool(r, "draft")) continue;
                    string tag = JsonUtil.GetStr(r, "tag_name");
                    int m1, m2, m3; bool st;
                    if (!TryParseSemver(tag, out m1, out m2, out m3, out st)) continue;
                    if (m1 < 2 || (m1 == 2 && m2 < 6)) continue;
                    var assets = JsonUtil.GetArr(r, "assets");
                    if (assets == null) continue;
                    string pick = "";
                    foreach (var aObj in assets)
                    {
                        var a = aObj as Dictionary<string, object>;
                        if (a == null) continue;
                        string name = JsonUtil.GetStr(a, "name").ToLowerInvariant();
                        string url = JsonUtil.GetStr(a, "browser_download_url");
                        if (!name.EndsWith(".zip") || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
                        if (name.Contains("purerust") || name.Contains("win2012") || name.Contains("autoskh")) { pick = url; break; }
                        if (string.IsNullOrEmpty(pick)) pick = url;
                    }
                    if (!string.IsNullOrEmpty(pick) && (string.IsNullOrEmpty(bestTag) || CompareSemver(tag, bestTag) > 0))
                    {
                        bestTag = tag.Trim();
                        bestUrl = pick;
                    }
                }
                if (!string.IsNullOrEmpty(bestTag))
                {
                    latestTag = bestTag;
                    downloadUrl = bestUrl;
                    return true;
                }
            }
            catch { }
            return false;
        }

        public static UpdateCheckResult CheckLatest(int timeoutMs = 8000)
        {
            var res = new UpdateCheckResult { CurrentVersion = BrandSig.AppVersion };
            try
            {
                string tag, url;
                string body = HttpGetText(PortalBootstrapUrl, timeoutMs);
                if (!string.IsNullOrEmpty(body) && TryParsePortalBootstrap(body, out tag, out url))
                {
                    res.Ok = true;
                    res.LatestVersion = tag;
                    res.DownloadUrl = url;
                    res.HasUpdate = CompareSemver(tag, BrandSig.AppVersion) > 0;
                    return res;
                }
                string gh = HttpGetText(GithubReleasesUrl, timeoutMs);
                if (!string.IsNullOrEmpty(gh) && TryParseGithubReleases(gh, out tag, out url))
                {
                    res.Ok = true;
                    res.LatestVersion = tag;
                    res.DownloadUrl = url;
                    res.HasUpdate = CompareSemver(tag, BrandSig.AppVersion) > 0;
                    return res;
                }
                res.Error = "Không tìm thấy bản phát hành mới trên máy chủ.";
            }
            catch (Exception ex)
            {
                res.Error = ex.Message;
            }
            return res;
        }

        public static bool LaunchUpdater(string baseDir, int waitPid, string downloadUrl, string latestTag, out string err)
        {
            err = "";
            string updaterPath = Path.Combine(baseDir, "update.exe");
            if (!File.Exists(updaterPath))
            {
                err = "Không tìm thấy update.exe tại " + baseDir;
                return false;
            }
            var args = new StringBuilder();
            args.AppendFormat("--pid {0} --dir \"{1}\" --relaunch \"ModX_HTeam_AutoSKH.exe\"", waitPid, baseDir.TrimEnd('\\'));
            if (!string.IsNullOrWhiteSpace(downloadUrl))
                args.AppendFormat(" --url \"{0}\"", downloadUrl.Trim());
            if (!string.IsNullOrWhiteSpace(latestTag))
                args.AppendFormat(" --version \"{0}\"", latestTag.Trim());
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = updaterPath,
                    Arguments = args.ToString(),
                    WorkingDirectory = baseDir,
                    UseShellExecute = false
                };
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                err = ex.Message;
                return false;
            }
        }

        private static string NormalizeHttps(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string t = raw.Trim();
            if (t.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return t;
            if (t.StartsWith("/")) return PortalOrigin + t;
            return "";
        }

        private static string HttpGetText(string url, int timeoutMs)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = BrowserUa;
                req.Accept = "application/json";
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    return sr.ReadToEnd();
            }
            catch { return null; }
        }
    }
}
