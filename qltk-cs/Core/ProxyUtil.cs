using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ModX.AutoSkh.Core
{
    public class ProxyCheckResult
    {
        public ProxyItem Item;
        public bool Alive;
        public long PingMs;
        public string Error;
    }

    public static class ProxyUtil
    {
        public static bool TryParseLine(string raw, string defaultType, out ProxyItem item, out bool explicitType, out string err)
        {
            item = null;
            explicitType = false;
            err = "";
            if (string.IsNullOrWhiteSpace(raw)) { err = "Dòng trống"; return false; }

            var sb = new StringBuilder(raw.Length);
            foreach (char c in raw)
            {
                if (c != '\u200b' && c != '\ufeff' && c != '\r' && c != '"' && c != '\'') sb.Append(c);
            }
            string line = sb.ToString().Trim();
            if (line.Length == 0 || line.StartsWith("#")) { err = "Dòng trống"; return false; }

            string pType = string.Equals(defaultType, "socks5", StringComparison.OrdinalIgnoreCase) ? "socks5" : "http";
            string work = line.TrimEnd('/');
            string low = work.ToLowerInvariant();

            if (low.StartsWith("socks5h://")) { pType = "socks5"; explicitType = true; work = work.Substring(10); }
            else if (low.StartsWith("socks5://")) { pType = "socks5"; explicitType = true; work = work.Substring(9); }
            else if (low.StartsWith("socks://")) { pType = "socks5"; explicitType = true; work = work.Substring(8); }
            else if (low.StartsWith("https://")) { pType = "http"; explicitType = true; work = work.Substring(8); }
            else if (low.StartsWith("http://")) { pType = "http"; explicitType = true; work = work.Substring(7); }
            else if (low.StartsWith("socks5 ") || low.StartsWith("socks5|") || low.StartsWith("socks5\t"))
            { pType = "socks5"; explicitType = true; work = work.Substring(7).Trim(); }
            else if (low.StartsWith("http ") || low.StartsWith("http|") || low.StartsWith("http\t"))
            { pType = "http"; explicitType = true; work = work.Substring(5).Trim(); }

            string host = "", user = "", pass = "";
            int port = 0;

            int at = work.LastIndexOf('@');
            if (at >= 0)
            {
                string left = work.Substring(0, at).Trim();
                string right = work.Substring(at + 1).Trim();
                if (SplitHostPort(right, out host, out port)) SplitCred(left, out user, out pass);
                else if (SplitHostPort(left, out host, out port)) SplitCred(right, out user, out pass);
                else { err = "Sai định dạng host:port trong " + line; return false; }
            }
            else
            {
                var parts = new List<string>(work.Split(new[] { ':', '|', ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries));
                if (parts.Count >= 3)
                {
                    string f0 = parts[0].ToLowerInvariant();
                    if (f0 == "socks5" || f0 == "socks") { pType = "socks5"; explicitType = true; parts.RemoveAt(0); }
                    else if (f0 == "http" || f0 == "https") { pType = "http"; explicitType = true; parts.RemoveAt(0); }
                }
                if (parts.Count < 2) { err = "Sai định dạng proxy: " + line; return false; }

                int pTry;
                if (TryValidPort(parts[1], out pTry) && LooksLikeHost(parts[0]))
                {
                    host = parts[0].Trim();
                    port = pTry;
                    if (parts.Count >= 3) user = parts[2].Trim();
                    if (parts.Count >= 4) pass = string.Join(":", parts.GetRange(3, parts.Count - 3)).Trim();
                }
                else if (parts.Count >= 4 && TryValidPort(parts[parts.Count - 1], out pTry) && LooksLikeHost(parts[parts.Count - 2]))
                {
                    host = parts[parts.Count - 2].Trim();
                    port = pTry;
                    user = parts[0].Trim();
                    pass = string.Join(":", parts.GetRange(1, parts.Count - 3)).Trim();
                }
                else { err = "Port hoặc Host không hợp lệ: " + line; return false; }
            }

            if (!LooksLikeHost(host)) { err = "Host/IP proxy không hợp lệ"; return false; }
            item = new ProxyItem
            {
                Id = "px_" + Guid.NewGuid().ToString("N").Substring(0, 8),
                Raw = line,
                Type = pType,
                Host = host,
                Port = port,
                Username = user,
                Password = pass,
                Status = "unknown"
            };
            return true;
        }

        public static string FormatProxyUri(ProxyItem p)
        {
            if (p == null || string.IsNullOrWhiteSpace(p.Host) || p.Port <= 0) return "";
            string scheme = string.Equals(p.Type, "socks5", StringComparison.OrdinalIgnoreCase) ? "socks5" : "http";
            if (!string.IsNullOrEmpty(p.Username))
                return string.Format("{0}://{1}:{2}@{3}:{4}", scheme, p.Username, p.Password ?? "", p.Host, p.Port);
            return string.Format("{0}://{1}:{2}", scheme, p.Host, p.Port);
        }

        public static string FormatProxyUriFromRaw(string raw, string defaultType = "http")
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            string t = raw.Trim();
            if (string.Equals(t, "home", StringComparison.OrdinalIgnoreCase) || string.Equals(t, "direct", StringComparison.OrdinalIgnoreCase))
                return "";
            if (t.Contains("://")) return t;
            ProxyItem item; bool exp; string err;
            if (TryParseLine(t, defaultType, out item, out exp, out err)) return FormatProxyUri(item);
            return t;
        }

        public static ProxyCheckResult CheckOneAuto(string raw, string targetHost, int targetPort, int timeoutMs = 6000)
        {
            ProxyItem item; bool explicitType; string err;
            if (!TryParseLine(raw, "http", out item, out explicitType, out err))
                return new ProxyCheckResult { Alive = false, Error = err };

            var res = CheckOne(item, targetHost, targetPort, timeoutMs);
            if (!res.Alive && !explicitType)
            {
                item.Type = item.Type == "http" ? "socks5" : "http";
                var res2 = CheckOne(item, targetHost, targetPort, timeoutMs);
                if (res2.Alive) return res2;
            }
            return res;
        }

        public static ProxyCheckResult CheckOne(ProxyItem p, string targetHost, int targetPort, int timeoutMs = 6000)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using (var client = new TcpClient())
                {
                    var ar = client.BeginConnect(p.Host, p.Port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs))
                        throw new TimeoutException("Timeout kết nối proxy");
                    client.EndConnect(ar);
                    client.ReceiveTimeout = timeoutMs;
                    client.SendTimeout = timeoutMs;
                    var stream = client.GetStream();

                    if (string.Equals(p.Type, "socks5", StringComparison.OrdinalIgnoreCase))
                        HandshakeSocks5(stream, p, targetHost, targetPort);
                    else
                        HandshakeHttpConnect(stream, p, targetHost, targetPort);

                    // Probe TeaMobi NRO key exchange (-27) to verify real game port tunnel
                    stream.Write(new byte[] { 0xE5, 0x00, 0x00 }, 0, 3);
                    int b0 = stream.ReadByte();
                    if (b0 < 0) throw new IOException("Server đóng kết nối trước khi gửi khóa -27");
                }
                sw.Stop();
                p.Status = "live";
                p.PingMs = sw.ElapsedMilliseconds;
                p.LastCheckAt = TimeUtil.NowUnixMs();
                return new ProxyCheckResult { Item = p, Alive = true, PingMs = p.PingMs };
            }
            catch (Exception ex)
            {
                p.Status = "die";
                p.PingMs = 0;
                p.LastCheckAt = TimeUtil.NowUnixMs();
                return new ProxyCheckResult { Item = p, Alive = false, Error = ex.Message };
            }
        }

        public static bool ProbeNroServerDirect(string host, int port, int timeoutMs = 5000)
        {
            try
            {
                string dialHost = ResolveFreshIpv4(host) ?? host;
                using (var client = new TcpClient())
                {
                    var ar = client.BeginConnect(dialHost, port, null, null);
                    if (!ar.AsyncWaitHandle.WaitOne(timeoutMs)) return false;
                    client.EndConnect(ar);
                    client.ReceiveTimeout = timeoutMs;
                    client.SendTimeout = timeoutMs;
                    var stream = client.GetStream();
                    stream.Write(new byte[] { 0xE5, 0x00, 0x00 }, 0, 3);
                    int b0 = stream.ReadByte();
                    return b0 == 0xE5;
                }
            }
            catch { return false; }
        }

        /// Fresh UDP:53 A-record lookup (1.1.1.1 -> 8.8.8.8) bypassing stale OS/router DNS cache during maintenance recovery.
        public static string ResolveFreshIpv4(string host)
        {
            if (string.IsNullOrWhiteSpace(host)) return null;
            string h = host.Trim().TrimEnd('.');
            IPAddress lit;
            if (IPAddress.TryParse(h, out lit)) return h;
            if (!h.Contains(".") || string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                byte[] query = BuildDnsAQuery(h, 0x5A72);
                if (query == null) return null;
                var servers = new[] { new IPEndPoint(IPAddress.Parse("1.1.1.1"), 53), new IPEndPoint(IPAddress.Parse("8.8.8.8"), 53) };
                using (var udp = new UdpClient())
                {
                    udp.Client.SendTimeout = 800;
                    udp.Client.ReceiveTimeout = 1100;
                    foreach (var sv in servers)
                    {
                        try
                        {
                            udp.Send(query, query.Length, sv);
                            var ep = new IPEndPoint(IPAddress.Any, 0);
                            byte[] resp = udp.Receive(ref ep);
                            string ip = ParseDnsAResponse(resp, 0x5A72);
                            if (!string.IsNullOrEmpty(ip)) return ip;
                        }
                        catch { }
                    }
                }
            }
            catch { }
            return null;
        }

        private static byte[] BuildDnsAQuery(string host, ushort txId)
        {
            var labels = host.Split('.');
            var buf = new List<byte>(host.Length + 24);
            buf.Add((byte)(txId >> 8)); buf.Add((byte)(txId & 0xFF));
            buf.AddRange(new byte[] { 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 });
            foreach (var lbl in labels)
            {
                byte[] b = Encoding.ASCII.GetBytes(lbl);
                if (b.Length == 0 || b.Length > 63) return null;
                buf.Add((byte)b.Length);
                buf.AddRange(b);
            }
            buf.Add(0x00);
            buf.AddRange(new byte[] { 0x00, 0x01, 0x00, 0x01 });
            return buf.ToArray();
        }

        private static string ParseDnsAResponse(byte[] buf, ushort txId)
        {
            if (buf == null || buf.Length < 12) return null;
            ushort id = (ushort)((buf[0] << 8) | buf[1]);
            ushort flags = (ushort)((buf[2] << 8) | buf[3]);
            if (id != txId || (flags & 0x8000) == 0 || (flags & 0x000F) != 0) return null;
            int qd = (buf[4] << 8) | buf[5];
            int an = (buf[6] << 8) | buf[7];
            int pos = 12;
            for (int i = 0; i < qd; i++)
            {
                pos = SkipDnsName(buf, pos);
                if (pos < 0 || pos + 4 > buf.Length) return null;
                pos += 4;
            }
            for (int i = 0; i < an; i++)
            {
                pos = SkipDnsName(buf, pos);
                if (pos < 0 || pos + 10 > buf.Length) return null;
                int rtype = (buf[pos] << 8) | buf[pos + 1];
                int rclass = (buf[pos + 2] << 8) | buf[pos + 3];
                int rdlen = (buf[pos + 8] << 8) | buf[pos + 9];
                pos += 10;
                if (pos + rdlen > buf.Length) return null;
                if (rtype == 1 && rclass == 1 && rdlen == 4)
                    return string.Format("{0}.{1}.{2}.{3}", buf[pos], buf[pos + 1], buf[pos + 2], buf[pos + 3]);
                pos += rdlen;
            }
            return null;
        }

        private static int SkipDnsName(byte[] buf, int pos)
        {
            for (int step = 0; step < 64 && pos < buf.Length; step++)
            {
                byte b = buf[pos];
                if (b == 0) return pos + 1;
                if ((b & 0xC0) == 0xC0) return pos + 2 <= buf.Length ? pos + 2 : -1;
                if ((b & 0xC0) != 0) return -1;
                pos += 1 + b;
            }
            return -1;
        }

        public static List<ProxyItem> CheckBatch(List<ProxyItem> list, string targetHost, int targetPort, int concurrency = 16, Action<int, int> onProgress = null)
        {
            int done = 0;
            int total = list.Count;
            var opts = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Math.Min(concurrency, Math.Max(1, total))) };
            Parallel.ForEach(list, opts, p =>
            {
                var r = CheckOne(p, targetHost, targetPort, 6000);
                if (!r.Alive)
                {
                    ProxyItem tmp; bool exp; string err;
                    if (TryParseLine(p.Raw, p.Type, out tmp, out exp, out err) && !exp)
                    {
                        p.Type = string.Equals(p.Type, "socks5", StringComparison.OrdinalIgnoreCase) ? "http" : "socks5";
                        CheckOne(p, targetHost, targetPort, 6000);
                    }
                }
                int cur = Interlocked.Increment(ref done);
                if (onProgress != null) onProgress(cur, total);
            });
            return list;
        }

        private static void HandshakeHttpConnect(NetworkStream stream, ProxyItem p, string host, int port)
        {
            var sb = new StringBuilder();
            sb.AppendFormat("CONNECT {0}:{1} HTTP/1.1\r\nHost: {0}:{1}\r\n", host, port);
            if (!string.IsNullOrEmpty(p.Username))
            {
                string auth = Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Username + ":" + (p.Password ?? "")));
                sb.AppendFormat("Proxy-Authorization: Basic {0}\r\n", auth);
            }
            sb.Append("\r\n");
            byte[] req = Encoding.ASCII.GetBytes(sb.ToString());
            stream.Write(req, 0, req.Length);

            var hdr = new List<byte>(256);
            bool end = false;
            while (hdr.Count < 8192)
            {
                int b = stream.ReadByte();
                if (b < 0) throw new IOException("HTTP proxy đóng kết nối");
                hdr.Add((byte)b);
                int n = hdr.Count;
                if (n >= 4 && hdr[n - 4] == '\r' && hdr[n - 3] == '\n' && hdr[n - 2] == '\r' && hdr[n - 1] == '\n')
                {
                    end = true;
                    break;
                }
            }
            if (!end) throw new IOException("HTTP proxy header quá dài");
            string text = Encoding.ASCII.GetString(hdr.ToArray());
            int cr = text.IndexOf("\r\n", StringComparison.Ordinal);
            string first = cr >= 0 ? text.Substring(0, cr) : text;
            if (!first.Contains(" 200")) throw new IOException("HTTP proxy từ chối: " + first.Trim());
        }

        private static void HandshakeSocks5(NetworkStream stream, ProxyItem p, string host, int port)
        {
            bool hasAuth = !string.IsNullOrEmpty(p.Username);
            byte[] greet = hasAuth ? new byte[] { 0x05, 0x02, 0x00, 0x02 } : new byte[] { 0x05, 0x01, 0x00 };
            stream.Write(greet, 0, greet.Length);
            byte[] resp = ReadExact(stream, 2);
            if (resp[0] != 0x05) throw new IOException("Không phải SOCKS5");
            if (resp[1] == 0x02)
            {
                if (!hasAuth) throw new IOException("SOCKS5 yêu cầu user/pass");
                byte[] ub = Encoding.UTF8.GetBytes(p.Username);
                byte[] pb = Encoding.UTF8.GetBytes(p.Password ?? "");
                var auth = new byte[3 + ub.Length + pb.Length];
                auth[0] = 0x01; auth[1] = (byte)ub.Length;
                Buffer.BlockCopy(ub, 0, auth, 2, ub.Length);
                auth[2 + ub.Length] = (byte)pb.Length;
                Buffer.BlockCopy(pb, 0, auth, 3 + ub.Length, pb.Length);
                stream.Write(auth, 0, auth.Length);
                byte[] ar = ReadExact(stream, 2);
                if (ar[1] != 0x00) throw new IOException("Sai mật khẩu SOCKS5");
            }
            else if (resp[1] != 0x00) throw new IOException("SOCKS5 từ chối phương thức auth");

            byte[] hb = Encoding.ASCII.GetBytes(host);
            var req = new byte[7 + hb.Length];
            req[0] = 0x05; req[1] = 0x01; req[2] = 0x00; req[3] = 0x03; req[4] = (byte)hb.Length;
            Buffer.BlockCopy(hb, 0, req, 5, hb.Length);
            req[5 + hb.Length] = (byte)(port >> 8);
            req[6 + hb.Length] = (byte)(port & 0xFF);
            stream.Write(req, 0, req.Length);

            byte[] hdr = ReadExact(stream, 4);
            if (hdr[0] != 0x05 || hdr[1] != 0x00) throw new IOException("SOCKS5 CONNECT thất bại: " + hdr[1]);
            int rest = hdr[3] == 0x01 ? 6 : (hdr[3] == 0x04 ? 18 : (hdr[3] == 0x03 ? ReadExact(stream, 1)[0] + 2 : 0));
            if (rest > 0) ReadExact(stream, rest);
        }

        private static byte[] ReadExact(NetworkStream s, int count)
        {
            var buf = new byte[count];
            int got = 0;
            while (got < count)
            {
                int n = s.Read(buf, got, count - got);
                if (n <= 0) throw new IOException("Proxy đóng kết nối đột ngột");
                got += n;
            }
            return buf;
        }

        private static bool TryValidPort(string s, out int port)
        {
            return int.TryParse((s ?? "").Trim(), out port) && port > 0 && port <= 65535;
        }

        private static bool SplitHostPort(string s, out string host, out int port)
        {
            host = ""; port = 0;
            var p = s.Split(new[] { ':', '|', ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 2) return false;
            if (!TryValidPort(p[1], out port) || !LooksLikeHost(p[0])) return false;
            host = p[0].Trim();
            return true;
        }

        private static void SplitCred(string s, out string user, out string pass)
        {
            int idx = s.IndexOfAny(new[] { ':', '|', ',', ';' });
            if (idx >= 0) { user = s.Substring(0, idx).Trim(); pass = s.Substring(idx + 1).Trim(); }
            else { user = s.Trim(); pass = ""; }
        }

        private static bool LooksLikeHost(string h)
        {
            h = (h ?? "").Trim();
            if (h.Length == 0 || h.IndexOfAny(new[] { ' ', '\t', '/', '\\' }) >= 0) return false;
            IPAddress ip;
            if (IPAddress.TryParse(h, out ip)) return true;
            return h.Contains(".") || string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase);
        }
    }
}
