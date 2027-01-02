using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using ModX.AutoSkh.Core;

namespace ModX.AutoSkh.UI
{
    public sealed class BulkAddAccountDialog : Form
    {
        private readonly DataStore _store;
        private readonly TextBox _txtLines;
        private readonly ComboBox _cbServer;
        private readonly ComboBox _cbProfile;
        private readonly TextBox _txtTag;

        public BulkAddAccountDialog(DataStore store)
        {
            _store = store;
            Text = "Nhập tài khoản (hỗ trợ acc Guest User* không mật khẩu)";
            Size = new Size(560, 400);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.BgCanvas;
            ForeColor = Theme.TextPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;

            var lbl = Theme.MakeLabel("Mỗi dòng: taikhoan|matkhau  hoặc  taikhoan|matkhau|sv  hoặc  User123456 (acc chơi ngay)", true);
            lbl.Dock = DockStyle.Top; lbl.Padding = new Padding(10, 8, 10, 4);

            _txtLines = Theme.MakeTextBox(520, true);
            _txtLines.Dock = DockStyle.Fill;
            _txtLines.Font = Theme.FontMono;
            _txtLines.ScrollBars = ScrollBars.Vertical;

            var optBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, BackColor = Theme.BgSurface, Padding = new Padding(8, 8, 8, 4) };
            _cbServer = Theme.MakeCombo(130);
            foreach (var s in _store.GetServers()) _cbServer.Items.Add(s.Id + " — " + s.Name);
            if (_cbServer.Items.Count > 0) _cbServer.SelectedIndex = 0;

            _cbProfile = Theme.MakeCombo(165);
            foreach (var p in _store.GetProfiles()) _cbProfile.Items.Add(p.Id + " — " + p.Name);
            if (_cbProfile.Items.Count > 0) _cbProfile.SelectedIndex = 0;

            _txtTag = Theme.MakeTextBox(95);
            optBar.Controls.AddRange(new Control[] { Theme.MakeLabel("SV:", true), _cbServer, Theme.MakeLabel("Profile:", true), _cbProfile, Theme.MakeLabel("Tag:", true), _txtTag });

            var btnBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.BgCanvas, Padding = new Padding(8, 6, 8, 6) };
            var btnOk = Theme.MakeBtn("Thêm tài khoản", Theme.AccentGreen, 130);
            var btnCancel = Theme.MakeBtn("Hủy", Theme.BgCard, 80);
            btnOk.Click += (s, e) => DoImport();
            btnCancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            btnBar.Controls.AddRange(new Control[] { btnOk, btnCancel });

            var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 4) };
            wrap.Controls.Add(_txtLines);
            Controls.AddRange(new Control[] { wrap, lbl, optBar, btnBar });
        }

        private void DoImport()
        {
            var servers = _store.GetServers();
            var profiles = _store.GetProfiles();
            string defSv = _cbServer.SelectedIndex >= 0 ? servers[_cbServer.SelectedIndex].Id : "sv1";
            string defProf = _cbProfile.SelectedIndex >= 0 ? profiles[_cbProfile.SelectedIndex].Id : "prof_tdlt";
            string tag = (_txtTag.Text ?? "").Trim();

            int added = 0;
            foreach (var raw in (_txtLines.Text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                var parts = line.Split(new[] { '|', '\t', ' ' }, StringSplitOptions.None);
                string u = parts[0].Trim();
                if (u.Length == 0) continue;
                string p = parts.Length >= 2 ? parts[1].Trim() : "";
                string sv = defSv;
                if (parts.Length >= 3 && !string.IsNullOrWhiteSpace(parts[2]))
                {
                    string rawSv = parts[2].Trim().ToLowerInvariant();
                    var m = servers.FirstOrDefault(x => x.Id.Equals(rawSv, StringComparison.OrdinalIgnoreCase)
                        || x.Id.Equals("sv" + rawSv, StringComparison.OrdinalIgnoreCase)
                        || x.Name.ToLowerInvariant().Contains(rawSv));
                    if (m != null) sv = m.Id;
                }
                _store.SaveAccount(new Account
                {
                    Username = u, Password = p, ServerId = sv, ProfileId = defProf, Tag = tag, MapId = -1, ZoneMode = "profile", ProxyId = "auto"
                });
                added++;
            }
            if (added == 0) { MessageBox.Show(this, "Không có dòng tài khoản hợp lệ!", "Chú ý"); return; }
            DialogResult = DialogResult.OK;
        }
    }

    public sealed class EditAccountDialog : Form
    {
        private readonly DataStore _store;
        private readonly Account _acc;
        private readonly TextBox _txtUser, _txtPass, _txtTag, _txtNote, _txtCustomProxy;
        private readonly ComboBox _cbServer, _cbProfile, _cbMap, _cbZoneMode, _cbProxyMode;
        private readonly NumericUpDown _numZone, _numCx, _numCy;
        private readonly Label _lblPxStatus;
        public Account Result { get; private set; }

        public EditAccountDialog(DataStore store, Account acc)
        {
            _store = store; _acc = acc.Clone();
            Text = "Sửa tài khoản: " + acc.Username;
            Size = new Size(500, 490);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.BgCanvas; ForeColor = Theme.TextPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;

            var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12), BackColor = Theme.BgCanvas, AutoScroll = true };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            _txtUser = Theme.MakeTextBox(310); _txtUser.Text = _acc.Username;
            _txtPass = Theme.MakeTextBox(310); _txtPass.Text = _acc.Password ?? ""; _txtPass.UseSystemPasswordChar = true;
            _txtTag = Theme.MakeTextBox(310); _txtTag.Text = _acc.Tag ?? "";
            _txtNote = Theme.MakeTextBox(310); _txtNote.Text = _acc.Note ?? "";

            _cbServer = Theme.MakeCombo(310);
            var svs = _store.GetServers();
            foreach (var s in svs) _cbServer.Items.Add(s.Id + " — " + s.Name);
            _cbServer.SelectedIndex = Math.Max(0, svs.FindIndex(s => s.Id == _acc.ServerId));

            _cbProfile = Theme.MakeCombo(310);
            var profs = _store.GetProfiles();
            foreach (var p in profs) _cbProfile.Items.Add(p.Id + " — " + p.Name);
            _cbProfile.SelectedIndex = Math.Max(0, profs.FindIndex(p => p.Id == _acc.ProfileId));

            _cbMap = Theme.MakeCombo(310);
            var maps = Defaults.PresetSKHMaps();
            foreach (var m in maps) _cbMap.Items.Add(m);
            int mIdx = maps.FindIndex(m => m.Id == _acc.MapId);
            _cbMap.SelectedIndex = mIdx >= 0 ? mIdx : 0;

            _cbZoneMode = Theme.MakeCombo(150);
            _cbZoneMode.Items.AddRange(new object[] { "profile", "empty", "fixed" });
            _cbZoneMode.SelectedItem = _cbZoneMode.Items.Contains(_acc.ZoneMode) ? _acc.ZoneMode : "profile";
            _numZone = Theme.MakeNum(0, 99, _acc.ZoneId, 70);
            var zoneFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            zoneFlow.Controls.AddRange(new Control[] { _cbZoneMode, Theme.MakeLabel("Khu:", true), _numZone });

            _numCx = Theme.MakeNum(0, 9999, _acc.CoordX, 80);
            _numCy = Theme.MakeNum(0, 9999, _acc.CoordY, 80);
            var coordFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            coordFlow.Controls.AddRange(new Control[] { Theme.MakeLabel("X:", true), _numCx, Theme.MakeLabel("Y:", true), _numCy });

            _cbProxyMode = Theme.MakeCombo(310);
            _cbProxyMode.Items.AddRange(new object[] { "auto", "home", "custom" });
            foreach (var px in _store.GetProxies()) _cbProxyMode.Items.Add(px.Id + " | " + px.Host + ":" + px.Port);
            int pIdx = 0;
            for (int i = 0; i < _cbProxyMode.Items.Count; i++)
                if (_cbProxyMode.Items[i].ToString().StartsWith(_acc.ProxyId)) { pIdx = i; break; }
            _cbProxyMode.SelectedIndex = pIdx;

            _txtCustomProxy = Theme.MakeTextBox(220); _txtCustomProxy.Text = _acc.CustomProxy ?? "";
            var btnCheckPx = Theme.MakeBtn("Check", Theme.AccentCyan, 75, 24);
            _lblPxStatus = Theme.MakeLabel("", true);
            btnCheckPx.Click += (s, e) => CheckCustomProxy();
            var pxFlow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            pxFlow.Controls.AddRange(new Control[] { _txtCustomProxy, btnCheckPx });

            AddRow(tbl, "Tài khoản:", _txtUser);
            AddRow(tbl, "Mật khẩu:", _txtPass);
            AddRow(tbl, "Máy chủ:", _cbServer);
            AddRow(tbl, "Profile:", _cbProfile);
            AddRow(tbl, "Map override:", _cbMap);
            AddRow(tbl, "Chế độ Khu:", zoneFlow);
            AddRow(tbl, "Tọa độ Up Đệ:", coordFlow);
            AddRow(tbl, "Chế độ Proxy:", _cbProxyMode);
            AddRow(tbl, "Proxy riêng:", pxFlow);
            AddRow(tbl, "", _lblPxStatus);
            AddRow(tbl, "Nhãn (Tag):", _txtTag);
            AddRow(tbl, "Ghi chú:", _txtNote);

            var btnBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.BgSurface, Padding = new Padding(8, 7, 8, 7) };
            var btnSave = Theme.MakeBtn("Lưu thay đổi", Theme.AccentGreen, 120);
            var btnCancel = Theme.MakeBtn("Đóng", Theme.BgCard, 80);
            btnSave.Click += (s, e) => SaveAndClose();
            btnCancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            btnBar.Controls.AddRange(new Control[] { btnSave, btnCancel });

            Controls.AddRange(new Control[] { tbl, btnBar });
        }

        private static void AddRow(TableLayoutPanel tbl, string label, Control c)
        {
            int r = tbl.RowCount++;
            tbl.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tbl.Controls.Add(Theme.MakeLabel(label, true), 0, r);
            tbl.Controls.Add(c, 1, r);
        }

        private void CheckCustomProxy()
        {
            string raw = (_txtCustomProxy.Text ?? "").Trim();
            if (raw.Length == 0) { _lblPxStatus.Text = "Chưa nhập proxy riêng"; return; }
            var sv = _store.GetServers()[Math.Max(0, _cbServer.SelectedIndex)];
            _lblPxStatus.Text = "Đang kiểm tra...";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var res = ProxyUtil.CheckOneAuto(raw, sv.Host, sv.Port, 6000);
                if (!IsDisposed) BeginInvoke((Action)(() =>
                {
                    _lblPxStatus.ForeColor = res.Alive ? Theme.AccentGreen : Theme.AccentRed;
                    _lblPxStatus.Text = res.Alive ? ("LIVE (" + res.Item.Type + ", " + res.PingMs + "ms)") : ("DIE: " + res.Error);
                }));
            });
        }

        private void SaveAndClose()
        {
            var svs = _store.GetServers();
            var profs = _store.GetProfiles();
            _acc.Username = _txtUser.Text.Trim();
            _acc.Password = _txtPass.Text;
            _acc.Tag = _txtTag.Text.Trim();
            _acc.Note = _txtNote.Text.Trim();
            _acc.ServerId = svs[Math.Max(0, _cbServer.SelectedIndex)].Id;
            _acc.ProfileId = profs[Math.Max(0, _cbProfile.SelectedIndex)].Id;
            var mp = _cbMap.SelectedItem as MapPreset;
            _acc.MapId = mp != null ? mp.Id : -1;
            _acc.ZoneMode = _cbZoneMode.SelectedItem.ToString();
            _acc.ZoneId = (int)_numZone.Value;
            _acc.CoordX = (int)_numCx.Value;
            _acc.CoordY = (int)_numCy.Value;
            string pxSel = _cbProxyMode.SelectedItem.ToString();
            _acc.ProxyId = pxSel.Contains("|") ? pxSel.Split('|')[0].Trim() : pxSel;
            _acc.CustomProxy = _txtCustomProxy.Text.Trim();
            Result = _store.SaveAccount(_acc);
            DialogResult = DialogResult.OK;
        }
    }

    public sealed class BulkAssignDialog : Form
    {
        public string ProfileId = "";
        public string ServerId = "";
        public string ProxyId = "";
        public bool ChangeMap;
        public int MapId = -1;

        public BulkAssignDialog(DataStore store, int count)
        {
            Text = "Gán cấu hình cho " + count + " tài khoản";
            Size = new Size(430, 260);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.BgCanvas; ForeColor = Theme.TextPrimary;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false;

            var tbl = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(12) };
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
            tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

            var cbProf = Theme.MakeCombo(260); cbProf.Items.Add("(Giữ nguyên)");
            var profs = store.GetProfiles(); foreach (var p in profs) cbProf.Items.Add(p.Name); cbProf.SelectedIndex = 0;

            var cbSv = Theme.MakeCombo(260); cbSv.Items.Add("(Giữ nguyên)");
            var svs = store.GetServers(); foreach (var s in svs) cbSv.Items.Add(s.Name); cbSv.SelectedIndex = 0;

            var cbPx = Theme.MakeCombo(260); cbPx.Items.AddRange(new object[] { "(Giữ nguyên)", "auto", "home" }); cbPx.SelectedIndex = 0;

            var cbMap = Theme.MakeCombo(260); cbMap.Items.Add("(Giữ nguyên)");
            var maps = Defaults.PresetSKHMaps(); foreach (var m in maps) cbMap.Items.Add(m); cbMap.SelectedIndex = 0;

            tbl.Controls.Add(Theme.MakeLabel("Profile:", true), 0, 0); tbl.Controls.Add(cbProf, 1, 0);
            tbl.Controls.Add(Theme.MakeLabel("Máy chủ:", true), 0, 1); tbl.Controls.Add(cbSv, 1, 1);
            tbl.Controls.Add(Theme.MakeLabel("Proxy:", true), 0, 2); tbl.Controls.Add(cbPx, 1, 2);
            tbl.Controls.Add(Theme.MakeLabel("Map:", true), 0, 3); tbl.Controls.Add(cbMap, 1, 3);

            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 44, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.BgSurface, Padding = new Padding(8, 7, 8, 7) };
            var ok = Theme.MakeBtn("Áp dụng", Theme.AccentGreen, 100);
            var cancel = Theme.MakeBtn("Hủy", Theme.BgCard, 80);
            ok.Click += (s, e) =>
            {
                if (cbProf.SelectedIndex > 0) ProfileId = profs[cbProf.SelectedIndex - 1].Id;
                if (cbSv.SelectedIndex > 0) ServerId = svs[cbSv.SelectedIndex - 1].Id;
                if (cbPx.SelectedIndex > 0) ProxyId = cbPx.SelectedItem.ToString();
                if (cbMap.SelectedIndex > 0) { ChangeMap = true; MapId = maps[cbMap.SelectedIndex - 1].Id; }
                DialogResult = DialogResult.OK;
            };
            cancel.Click += (s, e) => DialogResult = DialogResult.Cancel;
            bar.Controls.AddRange(new Control[] { ok, cancel });
            Controls.AddRange(new Control[] { tbl, bar });
        }
    }

    public sealed class AccountDetailDialog : Form
    {
        public AccountDetailDialog(AccountRowView row)
        {
            var rt = row.Runtime;
            Text = "X-Ray: " + row.Account.Username + " (" + row.ServerName + ")";
            Size = new Size(640, 500);
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.BgCanvas; ForeColor = Theme.TextPrimary;

            var txt = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
                BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, Font = Theme.FontMono, BorderStyle = BorderStyle.None
            };
            var sb = new StringBuilder();
            sb.AppendLine("=== THÔNG TIN LIVE ===");
            sb.AppendLine(string.Format("Nhân vật : {0} ({1}) | SM: {2:N0} | Vàng: {3:N0} | Ngọc: {4} + {5} khóa", rt.CharName, rt.Planet, rt.Power, rt.Gold, rt.Gem, rt.GemLock));
            sb.AppendLine(string.Format("Vị trí   : Map {0} ({1}) · Khu {2} ({3}/{4}) · Tọa độ ({5},{6}) · Map riêng: {7}", rt.MapId, rt.MapName, rt.ZoneId, rt.ZonePlayers, rt.ZoneMax, rt.CX, rt.CY, rt.InPrivateMap ? "CÓ " + rt.TicketRemain : "Không"));
            sb.AppendLine(string.Format("Chiến đấu: [{0}] {1} | Mob: {2} | Skill: {3} | {4} hit/p (Tổng {5}) | LastExp: {6}s", rt.FsmState, rt.StatusText, rt.TargetMob, rt.ActiveSkill, rt.HitsPerMin, rt.TotalHits, rt.LastExpSec));
            sb.AppendLine(string.Format("Buff/Mầm : TĐLT={0} ({1}p) | Cỏ={2} | Mầm={3} ({4}) | MM={5}% ({6}) | Danh hiệu={7} ({8})", rt.HasTDLTActive ? "BẬT" : "Tắt", rt.TDLTMinutes, rt.HasLuckyGrass ? "CÓ" : "Không", rt.IsNewMember ? "CÒN" : "Hết", rt.MamRemain, rt.LuckPercent, rt.LuckDetail, rt.TitleName, rt.TitleRemain));
            sb.AppendLine(string.Format("Túi/Rương: Túi {0}/{1} · Rương {2}/{3} · SKH: {4} · Sao: {5} · Proxy: {6}", rt.BagUsed, rt.BagMax, rt.BoxUsed, rt.BoxMax, rt.SKHCount, rt.StarCount, rt.ActiveProxy));
            sb.AppendLine();
            sb.AppendLine("=== ĐỒ SKH & SAO HIỆN CÓ (" + rt.Loot.Count + ") ===");
            foreach (var it in rt.Loot)
                sb.AppendLine(string.Format("  [{0}] {1} ({2}) {3} {4}", it.Location.ToUpperInvariant(), it.Name, it.Slot, it.IsSKH ? "SKH:" + it.SetName : "", it.Stars > 0 ? it.Stars + "★" : ""));
            sb.AppendLine();
            sb.AppendLine("=== SỰ KIỆN GẦN NHẤT ===");
            foreach (var ev in rt.RecentEvents) sb.AppendLine("  " + ev);
            txt.Text = sb.ToString();

            var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10) };
            pad.Controls.Add(txt);
            Controls.Add(pad);
        }
    }
}
