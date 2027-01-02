using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using ModX.AutoSkh.Core;
using ModX.AutoSkh.Engine;

namespace ModX.AutoSkh.UI
{
    public sealed class SettingsTab : UserControl
    {
        private readonly FleetManager _fleet;
        private NumericUpDown _nMaxTabs, _nSockPort, _nWinW, _nWinH, _nDelayMin, _nDelayMax, _nMaxAccPx, _nStartTimeout, _nMaxRst, _nMaxRam, _nMaintExitBefore, _nMaintReloginAfter;
        private CheckBox _ckGrid, _ckRotPx, _ckPrivacy, _ckSched, _ckMaint, _ckMaintSmart, _ckMaintProbe, _ckMaintLogin, _ckMaintTg, _ckCapOn, _ckTgOn, _ckTgSkh, _ckTgFull, _ckTgBox, _ckTgGem, _ckTgPx;
        private TextBox _txtExe, _txtSched, _txtMaintS, _txtMaintE, _txtCapUrl, _txtCapKey, _txtTgToken, _txtTgChat;
        private Label _lblCapRes, _lblTgRes;
        private DataGridView _gridSv;
        private TextBox _txtSvId, _txtSvName, _txtSvHost;
        private NumericUpDown _nSvPort;

        public SettingsTab(FleetManager fleet)
        {
            _fleet = fleet;
            Dock = DockStyle.Fill;
            BackColor = Theme.BgCanvas;

            var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.BgSurface, Padding = new Padding(10, 6, 10, 4) };
            var btnSave = Theme.MakeBtn("Lưu toàn bộ Cài đặt", Theme.AccentGreen, 180, 28);
            btnSave.Click += (s, e) => SaveSettings();
            topBar.Controls.Add(btnSave);

            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8, 6, 18, 12), BackColor = Theme.BgCanvas };
            var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 2 };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.Controls.Add(BuildVpsGroup(), 0, 0);
            root.Controls.Add(BuildSchedAndCaptchaGroup(), 1, 0);
            root.Controls.Add(BuildTelegramGroup(), 0, 1);
            root.Controls.Add(BuildServersGroup(), 1, 1);

            scroll.Controls.Add(root);
            Controls.Add(scroll);
            Controls.Add(topBar);
            LoadSettings();
        }

        private GroupBox BuildVpsGroup()
        {
            var g = Theme.MakeGroup("1. Hiệu năng VPS, Đa Tab & Bảo vệ RAM"); g.Dock = DockStyle.Fill;
            var t = NewTbl();
            _nMaxTabs = Theme.MakeNum(1, 500, 5, 70); _nSockPort = Theme.MakeNum(1024, 65535, 20268, 78);
            _nWinW = Theme.MakeNum(240, 1920, 380, 68); _nWinH = Theme.MakeNum(160, 1080, 240, 68);
            _nDelayMin = Theme.MakeNum(500, 30000, 2000, 74); _nDelayMax = Theme.MakeNum(500, 60000, 4000, 74);
            _nMaxAccPx = Theme.MakeNum(1, 50, 2, 60); _nStartTimeout = Theme.MakeNum(15, 300, 45, 65);
            _nMaxRst = Theme.MakeNum(1, 50, 5, 60); _nMaxRam = Theme.MakeNum(0, 4096, 380, 74);
            _txtExe = Theme.MakeTextBox(240);
            _ckGrid = Theme.MakeCheck("Tự xếp lưới cửa sổ");
            _ckRotPx = Theme.MakeCheck("Tự xoay Proxy khi Die");
            _ckPrivacy = Theme.MakeCheck("Ẩn tên tài khoản / nhân vật (Livestream)");

            AddR(t, "Số luồng / Port:", Row(_nMaxTabs, Theme.MakeLabel("Socket:", true), _nSockPort));
            AddR(t, "Cỡ cửa sổ:", Row(_nWinW, Theme.MakeLabel("x", true), _nWinH, _ckGrid));
            AddR(t, "Delay mở (ms):", Row(_nDelayMin, Theme.MakeLabel("–", true), _nDelayMax));
            AddR(t, "Proxy / Timeout:", Row(Theme.MakeLabel("Acc/Px:", true), _nMaxAccPx, Theme.MakeLabel("Timeout(s):", true), _nStartTimeout, _ckRotPx));
            AddR(t, "Bảo vệ VPS:", Row(Theme.MakeLabel("Max Rst/10p:", true), _nMaxRst, Theme.MakeLabel("Max RAM(MB):", true), _nMaxRam));
            AddR(t, "File Game EXE:", _txtExe);
            AddR(t, "Riêng tư:", _ckPrivacy);
            g.Controls.Add(t); return g;
        }

        private GroupBox BuildSchedAndCaptchaGroup()
        {
            var g = Theme.MakeGroup("2. Lịch Ca, Bảo trì (UTC+7) & Giải Captcha AI"); g.Dock = DockStyle.Fill;
            var t = NewTbl();
            _ckSched = Theme.MakeCheck("Bật lịch ca chạy (vd: 04:30-12:30, 16:30-00:30)");
            _txtSched = Theme.MakeTextBox(250);
            _ckMaint = Theme.MakeCheck("Lịch bảo trì hàng ngày (VN):");
            _txtMaintS = Theme.MakeTextBox(58); _txtMaintE = Theme.MakeTextBox(58);
            _ckMaintSmart = Theme.MakeCheck("Bảo trì thông minh (thoát sớm & tự vào lại từng SV)");
            _nMaintExitBefore = Theme.MakeNum(1, 30, 5, 52);
            _nMaintReloginAfter = Theme.MakeNum(5, 180, 35, 58);
            _ckMaintProbe = Theme.MakeCheck("Tự dò -27 mở lại");
            _ckMaintLogin = Theme.MakeCheck("Đăng nhập khi bảo trì");
            _ckMaintTg = Theme.MakeCheck("Báo Tele bảo trì");
            _ckCapOn = Theme.MakeCheck("Tự động giải Captcha");
            _txtCapUrl = Theme.MakeTextBox(250);
            _txtCapKey = Theme.MakeTextBox(185);
            var btnCheckCap = Theme.MakeBtn("Kiểm tra Key", Theme.AccentCyan, 105, 25);
            _lblCapRes = Theme.MakeLabel("", true);
            btnCheckCap.Click += (s, e) => TestCaptchaKey();

            AddR(t, "Lịch ca (VN):", _ckSched);
            AddR(t, "Khung giờ ca:", _txtSched);
            AddR(t, "Bảo trì lịch:", Row(_ckMaint, _txtMaintS, Theme.MakeLabel("–", true), _txtMaintE));
            AddR(t, "Thông minh:", _ckMaintSmart);
            AddR(t, "Ngưỡng (phút):", Row(Theme.MakeLabel("Thoát sớm:", true), _nMaintExitBefore, Theme.MakeLabel("Tối đa:", true), _nMaintReloginAfter, _ckMaintProbe));
            AddR(t, "Tự động:", Row(_ckMaintLogin, _ckMaintTg));
            AddR(t, "Captcha AI:", _ckCapOn);
            AddR(t, "Link API:", _txtCapUrl);
            AddR(t, "API Key:", Row(_txtCapKey, btnCheckCap));
            AddR(t, "Kết quả Key:", _lblCapRes);
            g.Controls.Add(t); return g;
        }

        private GroupBox BuildTelegramGroup()
        {
            var g = Theme.MakeGroup("3. Cảnh báo Telegram"); g.Dock = DockStyle.Fill;
            var t = NewTbl();
            _ckTgOn = Theme.MakeCheck("Bật gửi cảnh báo qua Telegram Bot");
            _txtTgToken = Theme.MakeTextBox(250);
            _txtTgChat = Theme.MakeTextBox(160);
            var btnTestTg = Theme.MakeBtn("Gửi tin test", Theme.AccentBlue, 112, 25);
            _lblTgRes = Theme.MakeLabel("", true);
            btnTestTg.Click += (s, e) => TestTelegram();
            _ckTgSkh = Theme.MakeCheck("Rớt đồ SKH"); _ckTgFull = Theme.MakeCheck("Đủ bộ 5/5");
            _ckTgBox = Theme.MakeCheck("Đầy rương"); _ckTgGem = Theme.MakeCheck("Thiếu ngọc"); _ckTgPx = Theme.MakeCheck("Proxy Die");

            AddR(t, "Kích hoạt:", _ckTgOn);
            AddR(t, "Bot Token:", _txtTgToken);
            AddR(t, "Chat ID:", Row(_txtTgChat, btnTestTg));
            AddR(t, "Sự kiện báo:", Row(_ckTgSkh, _ckTgFull, _ckTgBox, _ckTgGem, _ckTgPx));
            AddR(t, "Trạng thái:", _lblTgRes);
            g.Controls.Add(t); return g;
        }

        private GroupBox BuildServersGroup()
        {
            var g = Theme.MakeGroup("4. Danh sách Máy chủ NRO"); g.Dock = DockStyle.Fill;
            var box = new Panel { Dock = DockStyle.Top, Height = 250 };
            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 36, WrapContents = false };
            _txtSvId = Theme.MakeTextBox(58); _txtSvName = Theme.MakeTextBox(95); _txtSvHost = Theme.MakeTextBox(150);
            _nSvPort = Theme.MakeNum(1, 65535, 14445, 68);
            var btnAdd = Theme.MakeBtn("+ Lưu", Theme.AccentBlue, 68, 25);
            var btnDel = Theme.MakeBtn("Xóa", Theme.AccentRed, 54, 25);
            btnAdd.Click += (s, e) => UpsertServer();
            btnDel.Click += (s, e) => DeleteServer();
            bar.Controls.AddRange(new Control[] { _txtSvId, _txtSvName, _txtSvHost, _nSvPort, btnAdd, btnDel });

            _gridSv = Theme.MakeGrid();
            _gridSv.Columns.Add(new DataGridViewTextBoxColumn { Name = "id", HeaderText = "ID", Width = 62, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _gridSv.Columns.Add(new DataGridViewTextBoxColumn { Name = "name", HeaderText = "Tên SV", Width = 92, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _gridSv.Columns.Add(new DataGridViewTextBoxColumn { Name = "host", HeaderText = "Host", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });
            _gridSv.Columns.Add(new DataGridViewTextBoxColumn { Name = "port", HeaderText = "Port", Width = 58, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _gridSv.SelectionChanged += (s, e) =>
            {
                if (_gridSv.SelectedRows.Count == 0) return;
                var r = _gridSv.SelectedRows[0];
                _txtSvId.Text = Convert.ToString(r.Cells[0].Value);
                _txtSvName.Text = Convert.ToString(r.Cells[1].Value);
                _txtSvHost.Text = Convert.ToString(r.Cells[2].Value);
                int p; if (int.TryParse(Convert.ToString(r.Cells[3].Value), out p)) _nSvPort.Value = Math.Max(1, Math.Min(65535, p));
            };

            box.Controls.Add(_gridSv);
            box.Controls.Add(bar);
            g.Controls.Add(box);
            return g;
        }

        private static TableLayoutPanel NewTbl()
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 115));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return t;
        }

        private static void AddR(TableLayoutPanel t, string lbl, Control c)
        {
            int r = t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(Theme.MakeLabel(lbl, true), 0, r); t.Controls.Add(c, 1, r);
        }

        private static FlowLayoutPanel Row(params Control[] cs)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
            f.Controls.AddRange(cs); return f;
        }

        public void LoadSettings()
        {
            var st = _fleet.Store.GetSettings();
            _nMaxTabs.Value = Clamp(_nMaxTabs, st.MaxTabs); _nSockPort.Value = Clamp(_nSockPort, st.SocketPort);
            _nWinW.Value = Clamp(_nWinW, st.WindowWidth); _nWinH.Value = Clamp(_nWinH, st.WindowHeight);
            _nDelayMin.Value = Clamp(_nDelayMin, st.LoginDelayMinMs); _nDelayMax.Value = Clamp(_nDelayMax, st.LoginDelayMaxMs);
            _nMaxAccPx.Value = Clamp(_nMaxAccPx, st.MaxAccPerProxy); _nStartTimeout.Value = Clamp(_nStartTimeout, st.StartupTimeoutSec);
            _nMaxRst.Value = Clamp(_nMaxRst, st.MaxRestarts10Min); _nMaxRam.Value = Clamp(_nMaxRam, st.MaxTabRamMB);
            _txtExe.Text = st.GameExePath; _ckGrid.Checked = st.AutoArrangeGrid; _ckRotPx.Checked = st.AutoRotateProxy; _ckPrivacy.Checked = st.PrivacyMode;

            _ckSched.Checked = st.ScheduleEnabled;
            _txtSched.Text = string.Join(", ", (st.ScheduleWindows ?? new List<TimeWindow>()).Select(w => w.Start + "-" + w.End));
            _ckMaint.Checked = st.MaintenanceEnabled; _txtMaintS.Text = st.MaintenanceStart; _txtMaintE.Text = st.MaintenanceEnd;
            _ckMaintSmart.Checked = st.MaintSmartEnabled;
            _nMaintExitBefore.Value = Clamp(_nMaintExitBefore, st.MaintExitBeforeMin);
            _nMaintReloginAfter.Value = Clamp(_nMaintReloginAfter, st.MaintReloginAfterMin);
            _ckMaintProbe.Checked = st.MaintAutoProbeRelogin;
            _ckMaintLogin.Checked = st.MaintLoginOnMaint;
            _ckMaintTg.Checked = st.MaintNotifyTelegram;
            _ckCapOn.Checked = st.CaptchaAutoSolve; _txtCapUrl.Text = st.CaptchaUrl; _txtCapKey.Text = st.CaptchaApiKey;

            _ckTgOn.Checked = st.TelegramEnabled; _txtTgToken.Text = st.TelegramBotToken; _txtTgChat.Text = st.TelegramChatId;
            _ckTgSkh.Checked = st.NotifyOnSKH; _ckTgFull.Checked = st.NotifyOnFullSet; _ckTgBox.Checked = st.NotifyOnBoxFull;
            _ckTgGem.Checked = st.NotifyOnLowGem; _ckTgPx.Checked = st.NotifyOnProxyDie;
            RefreshServersGrid();
        }

        private void SaveSettings()
        {
            var st = _fleet.Store.GetSettings();
            st.MaxTabs = (int)_nMaxTabs.Value; st.SocketPort = (int)_nSockPort.Value;
            st.WindowWidth = (int)_nWinW.Value; st.WindowHeight = (int)_nWinH.Value;
            st.LoginDelayMinMs = (int)_nDelayMin.Value; st.LoginDelayMaxMs = (int)_nDelayMax.Value;
            st.MaxAccPerProxy = (int)_nMaxAccPx.Value; st.StartupTimeoutSec = (int)_nStartTimeout.Value;
            st.MaxRestarts10Min = (int)_nMaxRst.Value; st.MaxTabRamMB = (int)_nMaxRam.Value;
            st.GameExePath = _txtExe.Text.Trim(); st.AutoArrangeGrid = _ckGrid.Checked; st.AutoRotateProxy = _ckRotPx.Checked; st.PrivacyMode = _ckPrivacy.Checked;

            st.ScheduleEnabled = _ckSched.Checked;
            var wins = new List<TimeWindow>();
            foreach (var seg in (_txtSched.Text ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = seg.Trim().Split('-');
                if (p.Length == 2 && FleetManager.ParseHhMm(p[0]) >= 0 && FleetManager.ParseHhMm(p[1]) >= 0)
                    wins.Add(new TimeWindow(p[0].Trim(), p[1].Trim()));
            }
            if (wins.Count > 0) st.ScheduleWindows = wins;
            st.MaintenanceEnabled = _ckMaint.Checked; st.MaintenanceStart = _txtMaintS.Text.Trim(); st.MaintenanceEnd = _txtMaintE.Text.Trim();
            st.MaintSmartVer = 1;
            st.MaintSmartEnabled = _ckMaintSmart.Checked;
            st.MaintExitBeforeMin = (int)_nMaintExitBefore.Value;
            st.MaintReloginAfterMin = (int)_nMaintReloginAfter.Value;
            st.MaintAutoProbeRelogin = _ckMaintProbe.Checked;
            st.MaintLoginOnMaint = _ckMaintLogin.Checked;
            st.MaintNotifyTelegram = _ckMaintTg.Checked;
            st.CaptchaAutoSolve = _ckCapOn.Checked; st.CaptchaUrl = _txtCapUrl.Text.Trim(); st.CaptchaApiKey = _txtCapKey.Text.Trim();
            st.TelegramEnabled = _ckTgOn.Checked; st.TelegramBotToken = _txtTgToken.Text.Trim(); st.TelegramChatId = _txtTgChat.Text.Trim();
            st.NotifyOnSKH = _ckTgSkh.Checked; st.NotifyOnFullSet = _ckTgFull.Checked; st.NotifyOnBoxFull = _ckTgBox.Checked;
            st.NotifyOnLowGem = _ckTgGem.Checked; st.NotifyOnProxyDie = _ckTgPx.Checked;

            _fleet.Store.SaveSettings(st);
            _fleet.BroadcastPrivacy(st.PrivacyMode);
            MessageBox.Show(this, "Đã lưu cài đặt thành công!", "Thành công");
        }

        private void TestCaptchaKey()
        {
            string url = _txtCapUrl.Text.Trim(); string key = _txtCapKey.Text.Trim();
            _lblCapRes.ForeColor = Theme.TextMuted; _lblCapRes.Text = "Đang kiểm tra Key...";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var res = CaptchaClient.CheckKey(url, key);
                if (!IsDisposed) BeginInvoke((Action)(() =>
                {
                    _lblCapRes.ForeColor = res.Alive ? Theme.AccentGreen : Theme.AccentRed;
                    _lblCapRes.Text = res.Message + (string.IsNullOrEmpty(res.Detail) ? "" : " · " + res.Detail);
                }));
            });
        }

        private void TestTelegram()
        {
            string tk = _txtTgToken.Text.Trim(); string cid = _txtTgChat.Text.Trim();
            _lblTgRes.ForeColor = Theme.TextMuted; _lblTgRes.Text = "Đang gửi tin test...";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err; bool ok = TelegramClient.TrySend(tk, cid, "[AutoSKH C# QLTK] Kết nối Telegram OK!", out err);
                if (!IsDisposed) BeginInvoke((Action)(() =>
                {
                    _lblTgRes.ForeColor = ok ? Theme.AccentGreen : Theme.AccentRed;
                    _lblTgRes.Text = ok ? "Gửi thành công!" : ("Lỗi: " + err);
                }));
            });
        }

        private void RefreshServersGrid()
        {
            _gridSv.Rows.Clear();
            foreach (var s in _fleet.Store.GetServers()) _gridSv.Rows.Add(s.Id, s.Name, s.Host, s.Port);
        }

        private void UpsertServer()
        {
            string id = _txtSvId.Text.Trim(), name = _txtSvName.Text.Trim(), host = _txtSvHost.Text.Trim();
            if (id.Length == 0 || host.Length == 0) return;
            var list = _fleet.Store.GetServers();
            var cur = list.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (cur == null) list.Add(new ServerConfig { Id = id, Name = name.Length > 0 ? name : id, Host = host, Port = (int)_nSvPort.Value });
            else { cur.Name = name.Length > 0 ? name : id; cur.Host = host; cur.Port = (int)_nSvPort.Value; }
            _fleet.Store.SaveServers(list);
            RefreshServersGrid();
        }

        private void DeleteServer()
        {
            string id = _txtSvId.Text.Trim();
            var list = _fleet.Store.GetServers();
            if (list.Count <= 1) return;
            list.RemoveAll(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            _fleet.Store.SaveServers(list);
            RefreshServersGrid();
        }

        private static decimal Clamp(NumericUpDown n, decimal v) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }
    }
}
