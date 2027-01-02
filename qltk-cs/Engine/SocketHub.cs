using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.Engine
{
    public sealed class SocketHub : IDisposable
    {
        private sealed class ClientConn
        {
            public string AccountId;
            public TcpClient Tcp;
            public StreamWriter Writer;
            public readonly object WriteLock = new object();

            public bool Send(string cmd, object data)
            {
                try
                {
                    var obj = new Dictionary<string, object> { { "cmd", cmd } };
                    if (data != null) obj["data"] = data;
                    string line = JsonUtil.SerializeDynamic(obj);
                    lock (WriteLock)
                    {
                        Writer.WriteLine(line);
                        Writer.Flush();
                    }
                    return true;
                }
                catch { return false; }
            }
        }

        private readonly int _port;
        private readonly object _lock = new object();
        private readonly Dictionary<string, ClientConn> _clients = new Dictionary<string, ClientConn>();
        private TcpListener _listener;
        private volatile bool _closed;

        public Func<string, string, int, string, bool> ValidateHello;
        public Action<string, string, int, string> OnHello;
        public Action<string, Dictionary<string, object>> OnTelemetry;
        public Action<string, string, string> OnEvent;
        public Action<string, string, string, string> OnCaptcha;
        public Action<string> OnDisconnect;

        public int Port { get { return _port; } }

        public SocketHub(int port)
        {
            _port = port;
        }

        public void Start()
        {
            _listener = new TcpListener(IPAddress.Loopback, _port);
            _listener.Start();
            var t = new Thread(AcceptLoop) { IsBackground = true, Name = "SkhSocketHub" };
            t.Start();
        }

        private void AcceptLoop()
        {
            while (!_closed)
            {
                try
                {
                    var tcp = _listener.AcceptTcpClient();
                    tcp.NoDelay = true;
                    ThreadPool.QueueUserWorkItem(_ => ServeClient(tcp));
                }
                catch
                {
                    if (_closed) return;
                }
            }
        }

        private void ServeClient(TcpClient tcp)
        {
            string accountId = "";
            ClientConn cc = null;
            try
            {
                tcp.ReceiveTimeout = 20000;
                tcp.SendTimeout = 5000;
                var stream = tcp.GetStream();
                var reader = new StreamReader(stream, JsonUtil.Utf8NoBom, false, 16384);
                var writer = new StreamWriter(stream, JsonUtil.Utf8NoBom, 8192);
                cc = new ClientConn { Tcp = tcp, Writer = writer };

                string line;
                while (!_closed && (line = reader.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var msg = JsonUtil.DeserializeDict(line);
                    if (msg == null) continue;

                    string type = JsonUtil.GetStr(msg, "type");
                    string acc = JsonUtil.GetStr(msg, "account_id");
                    string user = JsonUtil.GetStr(msg, "username");
                    int pid = JsonUtil.GetInt(msg, "pid");
                    string sig = JsonUtil.GetStr(msg, "sig");

                    if (accountId.Length == 0)
                    {
                        if (type != "hello" || acc.Length == 0) return;
                        if (ValidateHello != null && !ValidateHello(acc, user, pid, sig))
                        {
                            cc.Send("exit", null);
                            return;
                        }
                        accountId = acc;
                        cc.AccountId = accountId;
                        if (!Register(accountId, cc)) return;
                    }
                    else if (acc.Length > 0 && acc != accountId)
                    {
                        continue;
                    }

                    tcp.ReceiveTimeout = 120000;
                    var payload = JsonUtil.GetObj(msg, "payload");

                    if (type == "hello")
                    {
                        if (OnHello != null) OnHello(accountId, user, pid, sig);
                    }
                    else if (type == "telemetry" && payload != null)
                    {
                        if (OnTelemetry != null) OnTelemetry(accountId, payload);
                    }
                    else if (type == "event" && payload != null)
                    {
                        if (OnEvent != null) OnEvent(accountId, JsonUtil.GetStr(payload, "kind"), JsonUtil.GetStr(payload, "message"));
                    }
                    else if (type == "captcha" && payload != null)
                    {
                        if (OnCaptcha != null)
                            OnCaptcha(accountId, JsonUtil.GetStr(payload, "request_id"), JsonUtil.GetStr(payload, "image_b64"), JsonUtil.GetStr(payload, "hint"));
                    }
                }
            }
            catch { }
            finally
            {
                try { tcp.Close(); } catch { }
                if (accountId.Length > 0 && cc != null && Unregister(accountId, cc))
                {
                    if (OnDisconnect != null) OnDisconnect(accountId);
                }
            }
        }

        private bool Register(string id, ClientConn cc)
        {
            ClientConn old = null;
            lock (_lock)
            {
                if (_closed) return false;
                _clients.TryGetValue(id, out old);
                _clients[id] = cc;
            }
            if (old != null && old != cc)
            {
                try { old.Tcp.Close(); } catch { }
            }
            return true;
        }

        private bool Unregister(string id, ClientConn cc)
        {
            lock (_lock)
            {
                ClientConn cur;
                if (_clients.TryGetValue(id, out cur) && cur == cc)
                {
                    _clients.Remove(id);
                    return true;
                }
                return false;
            }
        }

        public bool SendTo(string accountId, string cmd, object data = null)
        {
            ClientConn cc;
            lock (_lock) { if (!_clients.TryGetValue(accountId, out cc)) return false; }
            return cc.Send(cmd, data);
        }

        public bool SendRawProfile(string accountId, FarmProfile profile)
        {
            var dict = JsonUtil.DeserializeDict(JsonUtil.Serialize(profile));
            return SendTo(accountId, "profile_update", dict);
        }

        public void Broadcast(string cmd, object data = null)
        {
            List<ClientConn> list;
            lock (_lock) { list = new List<ClientConn>(_clients.Values); }
            foreach (var cc in list) cc.Send(cmd, data);
        }

        public bool IsConnected(string accountId)
        {
            lock (_lock) { return _clients.ContainsKey(accountId); }
        }

        public void Disconnect(string accountId)
        {
            ClientConn cc = null;
            lock (_lock)
            {
                if (_clients.TryGetValue(accountId, out cc)) _clients.Remove(accountId);
            }
            if (cc != null) { try { cc.Tcp.Close(); } catch { } }
        }

        public void Dispose()
        {
            _closed = true;
            try { if (_listener != null) _listener.Stop(); } catch { }
            List<ClientConn> list;
            lock (_lock) { list = new List<ClientConn>(_clients.Values); _clients.Clear(); }
            foreach (var cc in list) { try { cc.Tcp.Close(); } catch { } }
        }
    }
}
