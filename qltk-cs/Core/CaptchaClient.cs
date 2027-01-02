using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ModX.AutoSkh.Core
{
    public class CaptchaSolveResult
    {
        public string Answer = "";
        public string SampleId = "";
        public long LatencyMs;
        public string Error = "";
    }

    public class CaptchaKeyCheckResult
    {
        public bool Alive;
        public string Status = "error";
        public string Message = "";
        public string Detail = "";
        public long LatencyMs;
        public string Protocol = "";
    }

    public static class CaptchaClient
    {
        public const string DefaultApiUrl = "https://antibug.online/api/solve-text";
        private const string UserAgent = "ModX-HTeam-Auto/2.7";
        private static readonly Regex ReNonAlnum = new Regex("[^0-9A-Za-z]", RegexOptions.Compiled);
        private static readonly Regex ReSampleId = new Regex("^[0-9a-f]{16,64}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        static CaptchaClient()
        {
            ConfigureTlsForWin2012();
        }

        public static void ConfigureTlsForWin2012()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
            }
            catch { }
            ServicePointManager.ServerCertificateValidationCallback = (sender, cert, chain, errors) =>
            {
                if (errors == System.Net.Security.SslPolicyErrors.None) return true;
                // Win Server 2012 R2 often lacks ISRG Root X1 / GTS Root R4 in stale OS store for antibug.online / Telegram
                var req = sender as HttpWebRequest;
                if (req != null && cert != null)
                {
                    string h = req.Address.Host.ToLowerInvariant();
                    if (h == "antibug.online" || h.EndsWith(".antibug.online") || h == "api.telegram.org")
                        return true;
                }
                return false;
            };
        }

        public static string EffectiveUrl(string raw)
        {
            return string.IsNullOrWhiteSpace(raw) ? DefaultApiUrl : raw.Trim();
        }

        public static bool ParseAnswer(string raw, out string answer, out string errReason)
        {
            answer = ""; errReason = "";
            string trimmed = (raw ?? "").Trim();
            if (trimmed.Length == 0) { errReason = "phản hồi rỗng"; return false; }
            string low = trimmed.ToLowerInvariant();
            if (low.StartsWith("false|")) { errReason = trimmed.Substring(6).Trim(); return false; }
            if (trimmed.StartsWith("ERROR_")) { errReason = trimmed; return false; }

            string extracted = "";
            if (low.StartsWith("true|")) extracted = trimmed.Substring(5).Trim();
            else if (low.StartsWith("ok|")) extracted = trimmed.Substring(3).Trim();
            else if (trimmed.StartsWith("{"))
            {
                var obj = JsonUtil.DeserializeDict(trimmed);
                if (obj != null)
                {
                    if ((obj.ContainsKey("ok") && !JsonUtil.GetBool(obj, "ok", true)) ||
                        (obj.ContainsKey("success") && !JsonUtil.GetBool(obj, "success", true)))
                    {
                        errReason = FirstErrText(obj);
                        return false;
                    }
                    foreach (var k in new[] { "captcha", "text", "data", "result" })
                    {
                        string v = JsonUtil.GetStr(obj, k);
                        if (!string.IsNullOrWhiteSpace(v)) { extracted = v.Trim(); break; }
                    }
                    if (extracted.Length == 0)
                    {
                        string em = FirstErrText(obj);
                        if (em.Length > 0) { errReason = em; return false; }
                    }
                }
            }
            else extracted = trimmed;

            string clean = ReNonAlnum.Replace(extracted, "");
            if (clean.Length < 4 || clean.Length > 10)
            {
                errReason = "mã trả về không hợp lệ";
                return false;
            }
            answer = clean;
            return true;
        }

        public static CaptchaSolveResult SolveBase64(string rawUrl, string apiKey, string pngBase64)
        {
            string target = EffectiveUrl(rawUrl);
            string key = (apiKey ?? "").Trim();
            var sw = Stopwatch.StartNew();
            try
            {
                var sb = new StringBuilder();
                if (key.Length > 0) sb.Append("key=").Append(Uri.EscapeDataString(key)).Append('&');
                sb.Append("captcha=").Append(Uri.EscapeDataString(pngBase64 ?? ""));
                sb.Append("&image=").Append(Uri.EscapeDataString(pngBase64 ?? ""));

                string hdrSample;
                int code;
                string body = PostForm(target, sb.ToString(), key, 15000, out code, out hdrSample);
                sw.Stop();

                string ans, err;
                bool ok = ParseAnswer(body, out ans, out err);
                if (code >= 400 || !ok)
                    return new CaptchaSolveResult { LatencyMs = sw.ElapsedMilliseconds, Error = !string.IsNullOrEmpty(err) ? err : ("HTTP " + code) };

                string sid = (hdrSample ?? "").Trim().ToLowerInvariant();
                if (!ReSampleId.IsMatch(sid) && body.Trim().StartsWith("{"))
                {
                    var obj = JsonUtil.DeserializeDict(body);
                    string jsSid = JsonUtil.GetStr(obj, "sample_id").Trim().ToLowerInvariant();
                    if (ReSampleId.IsMatch(jsSid)) sid = jsSid; else sid = "";
                }
                else if (!ReSampleId.IsMatch(sid)) sid = "";

                return new CaptchaSolveResult { Answer = ans, SampleId = sid, LatencyMs = sw.ElapsedMilliseconds };
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new CaptchaSolveResult { LatencyMs = sw.ElapsedMilliseconds, Error = ex.Message };
            }
        }

        public static void SendFeedback(string rawUrl, string apiKey, string sampleId, bool accepted)
        {
            if (string.IsNullOrEmpty(sampleId) || !ReSampleId.IsMatch(sampleId)) return;
            try
            {
                Uri u = new Uri(EffectiveUrl(rawUrl));
                string fbUrl = u.Scheme + "://" + u.Authority + "/api/feedback";
                string json = JsonUtil.SerializeDynamic(new Dictionary<string, object>
                {
                    { "sample_id", sampleId },
                    { "accepted", accepted }
                });
                var req = (HttpWebRequest)WebRequest.Create(fbUrl);
                req.Method = "POST";
                req.ContentType = "application/json";
                req.UserAgent = UserAgent;
                req.Timeout = 6000;
                if (!string.IsNullOrWhiteSpace(apiKey)) req.Headers["X-API-Key"] = apiKey.Trim();
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                using (var rs = req.GetRequestStream()) rs.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse()) { }
            }
            catch { }
        }

        public static CaptchaKeyCheckResult CheckKey(string rawUrl, string apiKey)
        {
            string target = EffectiveUrl(rawUrl);
            Uri parsed;
            if (!Uri.TryCreate(target, UriKind.Absolute, out parsed) || (parsed.Scheme != "http" && parsed.Scheme != "https"))
                return new CaptchaKeyCheckResult { Status = "error", Message = "Link API phải bắt đầu bằng http:// hoặc https://" };

            string origin = parsed.Scheme + "://" + parsed.Authority;
            string key = (apiKey ?? "").Trim();

            if (key.Length == 0)
            {
                int code; long ms; string body;
                if (!TryGet(origin + "/api/health", "", 8000, out code, out body, out ms))
                    return new CaptchaKeyCheckResult { Status = "error", Message = body, LatencyMs = ms, Protocol = "health" };
                var m = JsonUtil.DeserializeDict(body);
                if (code == 200 && m != null && m.ContainsKey("require_key"))
                {
                    bool reqKey = JsonUtil.GetBool(m, "require_key") || JsonUtil.GetBool(m, "api_key_required");
                    if (!reqKey && JsonUtil.GetBool(m, "ready"))
                        return new CaptchaKeyCheckResult { Alive = true, Status = "alive", Message = "Server sống · Không yêu cầu Key (" + ms + "ms)", LatencyMs = ms, Protocol = "health" };
                    return new CaptchaKeyCheckResult { Status = "dead", Message = "Chưa nhập API Key (server yêu cầu key)", LatencyMs = ms, Protocol = "health" };
                }
                return new CaptchaKeyCheckResult { Status = "error", Message = "Chưa nhập API Key để kiểm tra", LatencyMs = ms };
            }

            // Tier 1: antibug.online /api/key-info
            {
                int code; long ms; string body;
                if (TryGet(origin + "/api/key-info?key=" + Uri.EscapeDataString(key), key, 8000, out code, out body, out ms))
                {
                    var m = JsonUtil.DeserializeDict(body);
                    if (m != null && m.ContainsKey("ok"))
                    {
                        if (!JsonUtil.GetBool(m, "ok"))
                            return new CaptchaKeyCheckResult { Status = code >= 500 ? "error" : "dead", Message = "Key ngủm: " + FirstErrText(m), LatencyMs = ms, Protocol = "key-info" };
                        bool enabled = !m.ContainsKey("enabled") || JsonUtil.GetBool(m, "enabled", true);
                        bool expired = JsonUtil.GetBool(m, "expired");
                        int daily = JsonUtil.GetInt(m, "daily_limit");
                        int used = JsonUtil.GetInt(m, "today_used");
                        int rpm = JsonUtil.GetInt(m, "rpm_limit");
                        string detail = string.Format("Hôm nay {0}/{1}{2}", used, daily > 0 ? daily.ToString() : "∞", rpm > 0 ? " · " + rpm + "/phút" : "");
                        if (!enabled) return new CaptchaKeyCheckResult { Status = "dead", Message = "Key đã bị khóa", Detail = detail, LatencyMs = ms, Protocol = "key-info" };
                        if (expired) return new CaptchaKeyCheckResult { Status = "dead", Message = "Key đã hết hạn", Detail = detail, LatencyMs = ms, Protocol = "key-info" };
                        if (daily > 0 && used >= daily) return new CaptchaKeyCheckResult { Status = "dead", Message = "Key hết lượt hôm nay", Detail = detail, LatencyMs = ms, Protocol = "key-info" };
                        return new CaptchaKeyCheckResult { Alive = true, Status = "alive", Message = "Key sống (" + ms + "ms)", Detail = detail, LatencyMs = ms, Protocol = "key-info" };
                    }
                }
            }

            // Tier 2: 2Captcha /res.php?action=getbalance
            {
                int code; long ms; string body;
                if (TryGet(origin + "/res.php?action=getbalance&json=1&key=" + Uri.EscapeDataString(key), "", 8000, out code, out body, out ms))
                {
                    var m = JsonUtil.DeserializeDict(body);
                    if (m != null && m.ContainsKey("status"))
                    {
                        string val = JsonUtil.GetStr(m, "request");
                        if (JsonUtil.GetInt(m, "status") != 1)
                            return new CaptchaKeyCheckResult { Status = "dead", Message = "Key ngủm: " + val, LatencyMs = ms, Protocol = "2captcha" };
                        return new CaptchaKeyCheckResult { Alive = true, Status = "alive", Message = "Key sống (" + ms + "ms)", Detail = "Số dư: " + val, LatencyMs = ms, Protocol = "2captcha" };
                    }
                }
            }

            // Tier 3: Auth probe without image
            var sw = Stopwatch.StartNew();
            try
            {
                int code; string hdr;
                string body = PostForm(target, "key=" + Uri.EscapeDataString(key), key, 8000, out code, out hdr);
                sw.Stop();
                if (code == 401 || code == 403 || code == 429)
                    return new CaptchaKeyCheckResult { Status = "dead", Message = "Key bị từ chối (HTTP " + code + ")", LatencyMs = sw.ElapsedMilliseconds, Protocol = "probe" };
                if (code >= 500 || code == 404)
                    return new CaptchaKeyCheckResult { Status = "error", Message = "Server lỗi HTTP " + code, LatencyMs = sw.ElapsedMilliseconds, Protocol = "probe" };
                return new CaptchaKeyCheckResult { Alive = true, Status = "alive", Message = "Key sống (" + sw.ElapsedMilliseconds + "ms)", Detail = "Xác thực OK", LatencyMs = sw.ElapsedMilliseconds, Protocol = "probe" };
            }
            catch (Exception ex)
            {
                sw.Stop();
                return new CaptchaKeyCheckResult { Status = "error", Message = ex.Message, LatencyMs = sw.ElapsedMilliseconds, Protocol = "probe" };
            }
        }

        private static bool TryGet(string url, string key, int timeoutMs, out int code, out string body, out long ms)
        {
            var sw = Stopwatch.StartNew();
            code = 0; body = "";
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.UserAgent = UserAgent;
                req.Timeout = timeoutMs;
                if (!string.IsNullOrEmpty(key)) req.Headers["X-API-Key"] = key;
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    code = (int)resp.StatusCode;
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                }
                sw.Stop(); ms = sw.ElapsedMilliseconds;
                return true;
            }
            catch (WebException wex)
            {
                sw.Stop(); ms = sw.ElapsedMilliseconds;
                var resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    code = (int)resp.StatusCode;
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = sr.ReadToEnd();
                    return true;
                }
                body = wex.Message;
                return false;
            }
            catch (Exception ex) { sw.Stop(); ms = sw.ElapsedMilliseconds; body = ex.Message; return false; }
        }

        private static string PostForm(string url, string formBody, string key, int timeoutMs, out int code, out string sampleHdr)
        {
            sampleHdr = ""; code = 0;
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "POST";
            req.ContentType = "application/x-www-form-urlencoded";
            req.UserAgent = UserAgent;
            req.Timeout = timeoutMs;
            if (!string.IsNullOrEmpty(key)) req.Headers["X-API-Key"] = key;
            byte[] data = Encoding.UTF8.GetBytes(formBody);
            using (var rs = req.GetRequestStream()) rs.Write(data, 0, data.Length);
            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                {
                    code = (int)resp.StatusCode;
                    sampleHdr = resp.Headers["X-Sample-Id"] ?? "";
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
                }
            }
            catch (WebException wex)
            {
                var resp = wex.Response as HttpWebResponse;
                if (resp != null)
                {
                    code = (int)resp.StatusCode;
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) return sr.ReadToEnd();
                }
                throw;
            }
        }

        private static string FirstErrText(Dictionary<string, object> obj)
        {
            foreach (var k in new[] { "error", "message", "errorDescription", "errorCode" })
            {
                string s = JsonUtil.GetStr(obj, k).Trim();
                if (s.Length > 0) return s;
            }
            return "";
        }
    }
}
