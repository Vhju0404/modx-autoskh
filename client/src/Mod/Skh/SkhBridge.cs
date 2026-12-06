using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Mod.Skh
{
    public readonly struct SkhInboundCmd
    {
        public readonly string Cmd;
        public readonly string RawDataJson;
        public SkhInboundCmd(string cmd, string rawDataJson) { Cmd = cmd; RawDataJson = rawDataJson; }
    }

    public struct SkhTelemetrySnapshot
    {
        public string CharName;
        public int Gender;
        public int MapId;
        public string MapName;
        public int ZoneId;
        public int ZonePlayers;
        public int ZoneMax;
        public int Cx;
        public int Cy;
        public bool InPrivateMap;
        public string TicketRemain;
        public int LastExpSec;
        public int HitsPerMin;
        public int TotalHits;
        public string TargetMob;
        public string ActiveSkill;
        public long Hp;
        public long HpMax;
        public long Mp;
        public long MpMax;
        public long Power;
        public long Gold;
        public int Gem;
        public int GemLock;
        public int TdltMinutes;
        public bool HasTdltActive;
        public bool HasLuckyGrass;
        public bool IsNewMember;
        public string MamRemain;
        public int LuckPercent;
        public string LuckDetail;
        public string TitleName;
        public string TitleRemain;
        public long TitleExpiryMs;
        public int BagUsed;
        public int BagMax;
        public int BoxUsed;
        public int BoxMax;
        public string FsmState;
        public string StatusText;
        public bool Paused;
        public bool BlackScreen;
        public string ActiveProxy;
        public bool LootReady;
        public List<SkhLootDto> Loot;
    }

    /// <summary>Cầu nối TCP NDJSON clean-room khớp 1-1 với Go QLTK Auto SKH (127.0.0.1:20268).</summary>
    public sealed class SkhBridge
    {
        private const string BrandTitle = "MOD X";
        private const string BrandTeam = "H TEAM";
        private const string BrandSessionKey = "HX9#2026!HTEAM@MODX";
        private const int MaxOutbound = 256;
        private const int MaxInbound = 256;
        private const int MaxLineChars = 262144;
        private const int MaxCommandsPerTick = 16;

        private readonly ConcurrentQueue<string> outbound = new ConcurrentQueue<string>();
        private readonly ConcurrentQueue<SkhInboundCmd> inbound = new ConcurrentQueue<SkhInboundCmd>();
        private volatile bool running;
        private volatile bool connected;
        private Thread worker;
        private int port;
        private string accountId = "";
        private string username = "";
        private int captchaSeq;

        public bool IsConnected => connected;

        public static string ComputeSessionSig(string accId)
            => FnvHex64($"{BrandTitle}:{BrandTeam}:{BrandSessionKey}:C:{(accId ?? "").Trim()}");

        public static string ComputeServerAck(string accId)
            => FnvHex64($"{BrandTeam}:{BrandTitle}:{BrandSessionKey}:S:{(accId ?? "").Trim()}");

        private static string FnvHex64(string s)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(s);
            ulong h = 14695981039346656037UL;
            for (int i = 0; i < bytes.Length; i++)
            {
                h ^= bytes[i];
                h *= 1099511628211UL;
            }
            return h.ToString("x16");
        }

        public void Start(int ipcPort, string accId, string user)
        {
            if (running || ipcPort <= 0 || string.IsNullOrWhiteSpace(accId)) return;
            port = ipcPort;
            accountId = accId.Trim();
            username = user ?? "";
            running = true;
            worker = new Thread(WorkerLoop) { IsBackground = true, Name = "SkhBridge" };
            worker.Start();
        }

        public void Stop()
        {
            running = false;
            connected = false;
            try { worker?.Join(400); } catch { }
            worker = null;
            while (outbound.TryDequeue(out _)) { }
            while (inbound.TryDequeue(out _)) { }
        }

        public void EnqueueRaw(string jsonLine)
        {
            if (!running || string.IsNullOrEmpty(jsonLine)) return;
            if (outbound.Count >= MaxOutbound) outbound.TryDequeue(out _);
            outbound.Enqueue(jsonLine);
        }

        public void SendEvent(string kind, string message, SkhLootDto? item = null)
        {
            if (!running || string.IsNullOrEmpty(kind)) return;
            using var ms = new MemoryStream(256);
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("type", "event");
                w.WriteString("account_id", accountId);
                w.WriteString("username", username);
                w.WritePropertyName("payload");
                w.WriteStartObject();
                w.WriteString("kind", kind);
                w.WriteString("message", message ?? "");
                if (item.HasValue)
                {
                    w.WritePropertyName("item");
                    WriteLoot(w, item.Value);
                }
                w.WriteEndObject();
                w.WriteEndObject();
            }
            EnqueueRaw(Encoding.UTF8.GetString(ms.ToArray()));
        }

        public string SendCaptcha(byte[] pngBytes, string hint)
        {
            if (!running || pngBytes == null || pngBytes.Length == 0 || pngBytes.Length > 131072) return "";
            string reqId = $"cap_{Environment.ProcessId}_{Interlocked.Increment(ref captchaSeq)}";
            using var ms = new MemoryStream(pngBytes.Length * 2 + 256);
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("type", "captcha");
                w.WriteString("account_id", accountId);
                w.WriteString("username", username);
                w.WritePropertyName("payload");
                w.WriteStartObject();
                w.WriteString("request_id", reqId);
                w.WriteString("image_b64", Convert.ToBase64String(pngBytes));
                if (!string.IsNullOrEmpty(hint)) w.WriteString("hint", hint);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            EnqueueRaw(Encoding.UTF8.GetString(ms.ToArray()));
            return reqId;
        }

        public void SendTelemetry(in SkhTelemetrySnapshot t)
        {
            if (!running || !connected) return;
            using var ms = new MemoryStream(1024);
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("type", "telemetry");
                w.WriteString("account_id", accountId);
                w.WriteString("username", username);
                w.WritePropertyName("payload");
                w.WriteStartObject();
                w.WriteString("char_name", t.CharName ?? "");
                w.WriteNumber("gender", t.Gender);
                w.WriteNumber("map_id", t.MapId);
                w.WriteString("map_name", t.MapName ?? "");
                w.WriteNumber("zone_id", t.ZoneId);
                w.WriteNumber("zone_players", t.ZonePlayers);
                w.WriteNumber("zone_max", t.ZoneMax);
                w.WriteNumber("cx", t.Cx);
                w.WriteNumber("cy", t.Cy);
                w.WriteBoolean("in_private_map", t.InPrivateMap);
                w.WriteString("ticket_remain", t.TicketRemain ?? "");
                w.WriteNumber("last_exp_sec", t.LastExpSec);
                w.WriteNumber("hits_per_min", t.HitsPerMin);
                w.WriteNumber("total_hits", t.TotalHits);
                w.WriteString("target_mob", t.TargetMob ?? "");
                w.WriteString("active_skill", t.ActiveSkill ?? "");
                w.WriteNumber("hp", t.Hp);
                w.WriteNumber("hp_max", t.HpMax);
                w.WriteNumber("mp", t.Mp);
                w.WriteNumber("mp_max", t.MpMax);
                w.WriteNumber("power", t.Power);
                w.WriteNumber("gold", t.Gold);
                w.WriteNumber("gem", t.Gem);
                w.WriteNumber("gem_lock", t.GemLock);
                w.WriteNumber("tdlt_minutes", t.TdltMinutes);
                w.WriteBoolean("has_tdlt_active", t.HasTdltActive);
                w.WriteBoolean("has_lucky_grass", t.HasLuckyGrass);
                w.WriteBoolean("is_new_member", t.IsNewMember);
                w.WriteString("mam_remain", t.MamRemain ?? "");
                w.WriteNumber("luck_percent", t.LuckPercent);
                w.WriteString("luck_detail", t.LuckDetail ?? "");
                w.WriteString("title_name", t.TitleName ?? "");
                w.WriteString("title_remain", t.TitleRemain ?? "");
                w.WriteNumber("title_expiry_ms", t.TitleExpiryMs);
                w.WriteNumber("bag_used", t.BagUsed);
                w.WriteNumber("bag_max", t.BagMax);
                w.WriteNumber("box_used", t.BoxUsed);
                w.WriteNumber("box_max", t.BoxMax);
                w.WriteString("fsm_state", t.FsmState ?? "IDLE");
                w.WriteString("status_text", t.StatusText ?? "");
                w.WriteBoolean("paused", t.Paused);
                w.WriteBoolean("black_screen", t.BlackScreen);
                w.WriteString("active_proxy", t.ActiveProxy ?? "");
                w.WriteBoolean("loot_ready", t.LootReady);
                if (t.Loot != null && t.Loot.Count > 0)
                {
                    w.WritePropertyName("loot");
                    w.WriteStartArray();
                    for (int i = 0; i < t.Loot.Count; i++) WriteLoot(w, t.Loot[i]);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
                w.WriteEndObject();
            }
            EnqueueRaw(Encoding.UTF8.GetString(ms.ToArray()));
        }

        public void PumpInbound(Action<SkhInboundCmd> handler)
        {
            if (handler == null) return;
            int n = 0;
            while (n < MaxCommandsPerTick && inbound.TryDequeue(out var cmd))
            {
                n++;
                try { handler(cmd); } catch { }
            }
        }

        private string BuildHelloJson()
        {
            using var ms = new MemoryStream(256);
            using (var w = new Utf8JsonWriter(ms))
            {
                w.WriteStartObject();
                w.WriteString("type", "hello");
                w.WriteString("account_id", accountId);
                w.WriteString("username", username);
                w.WriteNumber("pid", Environment.ProcessId);
                w.WriteString("sig", ComputeSessionSig(accountId));
                w.WriteEndObject();
            }
            return Encoding.UTF8.GetString(ms.ToArray());
        }

        private static void WriteLoot(Utf8JsonWriter w, SkhLootDto it)
        {
            w.WriteStartObject();
            w.WriteNumber("template_id", it.TemplateId);
            w.WriteString("name", it.Name);
            w.WriteNumber("type", it.Type);
            w.WriteString("slot", it.Slot);
            w.WriteBoolean("is_skh", it.IsSkh);
            w.WriteString("set_name", it.SetName);
            w.WriteNumber("stars", it.Stars);
            w.WriteString("location", it.Location);
            if (it.Options != null && it.Options.Length > 0)
            {
                w.WritePropertyName("options");
                w.WriteStartArray();
                for (int i = 0; i < it.Options.Length; i++) w.WriteStringValue(it.Options[i]);
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }

        private void WorkerLoop()
        {
            while (running)
            {
                TcpClient cli = null;
                try
                {
                    cli = new TcpClient { NoDelay = true };
                    cli.Connect("127.0.0.1", port);
                    using NetworkStream ns = cli.GetStream();
                    ns.ReadTimeout = 50;
                    using var writer = new StreamWriter(ns, new UTF8Encoding(false)) { AutoFlush = true };
                    using var reader = new StreamReader(ns, Encoding.UTF8, false, 4096, leaveOpen: true);

                    connected = true;
                    writer.WriteLine(BuildHelloJson());

                    var lineBuf = new StringBuilder(512);
                    char[] chunk = new char[1024];
                    long lastHb = Environment.TickCount64;

                    while (running && cli.Connected)
                    {
                        int drained = 0;
                        while (drained < 32 && outbound.TryDequeue(out string msg))
                        {
                            writer.WriteLine(msg);
                            drained++;
                            lastHb = Environment.TickCount64;
                        }
                        if (Environment.TickCount64 - lastHb >= 24000L)
                        {
                            lastHb = Environment.TickCount64;
                            SendEvent("login_heartbeat", "");
                        }

                        if (ns.DataAvailable)
                        {
                            int read = reader.Read(chunk, 0, chunk.Length);
                            if (read <= 0) break;
                            for (int i = 0; i < read; i++)
                            {
                                char ch = chunk[i];
                                if (ch == '\n')
                                {
                                    ParseInboundLine(lineBuf.ToString());
                                    lineBuf.Clear();
                                }
                                else if (ch != '\r' && lineBuf.Length < MaxLineChars)
                                {
                                    lineBuf.Append(ch);
                                }
                            }
                        }
                        else
                        {
                            Thread.Sleep(25);
                        }
                    }
                }
                catch { }
                finally
                {
                    connected = false;
                    try { cli?.Close(); } catch { }
                }
                if (running) Thread.Sleep(1500);
            }
        }

        private void ParseInboundLine(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("cmd", out var cmdEl)) return;
                string cmd = cmdEl.GetString() ?? "";
                if (string.IsNullOrEmpty(cmd)) return;
                string dataJson = root.TryGetProperty("data", out var dataEl) ? dataEl.GetRawText() : "";
                if (inbound.Count >= MaxInbound) inbound.TryDequeue(out _);
                inbound.Enqueue(new SkhInboundCmd(cmd, dataJson));
            }
            catch { }
        }
    }
}
