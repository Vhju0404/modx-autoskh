using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using ModX.AutoSkh.Core;
using ModX.AutoSkh.Engine;

namespace ModX.AutoSkh.UI
{
    public sealed class AccountsTab : UserControl
    {
        private readonly FleetManager _fleet;
        private readonly DataGridView _grid;
        private readonly TextBox _txtSearch;
        private readonly ComboBox _cbStatus;
        private readonly ComboBox _cbServer;
        private readonly Button _btnAutoHidden;
        private readonly Button _btnAutoVisible;
        private readonly Button _btnStopAll;
        private readonly Label _lblCount;
        private List<AccountRowView> _lastRows = new List<AccountRowView>();
        private string _lastServerHash = "";

        public AccountsTab(FleetManager fleet)
        {
            _fleet = fleet;
            Dock = DockStyle.Fill;
            BackColor = Theme.BgCanvas;

            var topBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 40, BackColor = Theme.BgSurface,
                Padding = new Padding(8, 5, 8, 4), WrapContents = false
            };
            _btnAutoHidden = Theme.MakeBtn("▶ Chạy Ẩn (Swarm)", Theme.AccentGreen);
            _btnAutoVisible = Theme.MakeBtn("▶ Chạy Hiện", Theme.AccentBlue);
            _btnStopAll = Theme.MakeBtn("■ Dừng tất cả", Theme.AccentRed);
            var btnArrange = Theme.MakeBtn("▦ Xếp lưới", Theme.BgCard);
            var btnAdd = Theme.MakeBtn("+ Nhập Acc", Theme.AccentPurple);
            var btnBulk = Theme.MakeBtn("Gán hàng loạt", Theme.BgCard);
            var btnExport = Theme.MakeBtn("Xuất TXT", Theme.BgCard);

            _btnAutoHidden.Click += (s, e) => ToggleAuto("headless");
            _btnAutoVisible.Click += (s, e) => ToggleAuto("visible");
            _btnStopAll.Click += (s, e) => { _fleet.StopAll(); RefreshData(); };
            btnArrange.Click += (s, e) => _fleet.ArrangeWindows();
            btnAdd.Click += (s, e) => { using (var d = new BulkAddAccountDialog(_fleet.Store)) if (d.ShowDialog(this) == DialogResult.OK) RefreshData(); };
            btnBulk.Click += (s, e) => RunBulkAssign();
            btnExport.Click += (s, e) => ExportAccounts();

            topBar.Controls.AddRange(new Control[] { _btnAutoHidden, _btnAutoVisible, _btnStopAll, btnArrange, btnAdd, btnBulk, btnExport });

            var filterBar = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 36, BackColor = Theme.BgCanvas,
                Padding = new Padding(8, 4, 8, 2), WrapContents = false
            };
            _txtSearch = Theme.MakeTextBox(190);
            _txtSearch.TextChanged += (s, e) => RenderRows();
            _cbStatus = Theme.MakeCombo(120);
            _cbStatus.Items.AddRange(new object[] { "Tất cả", "Đang chạy", "Đang nghỉ", "Đã xong", "Cảnh báo/Lỗi" });
            _cbStatus.SelectedIndex = 0;
            _cbStatus.SelectedIndexChanged += (s, e) => RenderRows();
            _cbServer = Theme.MakeCombo(120);
            _cbServer.SelectedIndexChanged += (s, e) => RenderRows();

            var btnRunSelH = Theme.MakeBtn("Chạy chọn (Ẩn)", Theme.BgCard, 0, 25);
            var btnRunSelV = Theme.MakeBtn("Chạy chọn (Hiện)", Theme.BgCard, 0, 25);
            var btnStopSel = Theme.MakeBtn("Dừng chọn", Theme.BgCard, 0, 25);
            var btnDelSel = Theme.MakeBtn("Xóa chọn", Color.FromArgb(127, 29, 29), 0, 25);
            _lblCount = Theme.MakeLabel("0 tài khoản", true);

            btnRunSelH.Click += (s, e) => { foreach (var id in SelectedIds()) _fleet.StartAccount(id, true); RefreshData(); };
            btnRunSelV.Click += (s, e) => { foreach (var id in SelectedIds()) _fleet.StartAccount(id, false); RefreshData(); };
            btnStopSel.Click += (s, e) => { foreach (var id in SelectedIds()) _fleet.StopAccount(id); RefreshData(); };
            btnDelSel.Click += (s, e) => DeleteSelected();

            filterBar.Controls.AddRange(new Control[] {
                Theme.MakeLabel("Tìm:", true), _txtSearch,
                Theme.MakeLabel("TT:", true), _cbStatus,
                Theme.MakeLabel("SV:", true), _cbServer,
                btnRunSelH, btnRunSelV, btnStopSel, btnDelSel, _lblCount
            });

            _grid = Theme.MakeGrid();
            BuildColumns();
            _grid.ContextMenuStrip = BuildContextMenu();
            _grid.CellDoubleClick += (s, e) => { if (e.RowIndex >= 0) OpenDetailForRow(e.RowIndex); };

            var gridWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 2, 8, 8), BackColor = Theme.BgCanvas };
            gridWrap.Controls.Add(_grid);

            Controls.Add(gridWrap);
            Controls.Add(filterBar);
            Controls.Add(topBar);
        }

        private void BuildColumns()
        {
            AddCol("stt", "#", 34, false);
            AddCol("user", "Tài khoản", 145, false);
            AddCol("char", "Nhân vật", 105, false);
            AddCol("sv", "Máy chủ", 74, false);
            AddCol("prof", "Profile", 118, false);
            AddCol("map", "Map / Khu", 110, false);
            AddCol("stats", "SM · Vàng · Ngọc", 145, false);
            AddCol("buff", "TĐLT · Mầm · MM", 125, false);
            AddCol("loot", "SKH / Sao", 86, false);
            AddCol("bag", "Túi / Rương", 94, false);
            AddCol("state", "Trạng thái", 160, true);
            AddCol("ram", "Mode / RAM", 96, false);
        }

        private void AddCol(string name, string header, int w, bool fill)
        {
            var col = new DataGridViewTextBoxColumn
            {
                Name = name, HeaderText = header, SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
                Width = w, MinimumWidth = Math.Min(w, 60)
            };
            _grid.Columns.Add(col);
        }

        private ContextMenuStrip BuildContextMenu()
        {
            var m = new ContextMenuStrip { BackColor = Theme.BgCard, ForeColor = Theme.TextPrimary, ShowImageMargin = false };
            Action<string, Action<List<string>>> add = (txt, fn) =>
            {
                var item = new ToolStripMenuItem(txt) { ForeColor = Theme.TextPrimary, BackColor = Theme.BgCard };
                item.Click += (s, e) => { var ids = SelectedIds(); if (ids.Count > 0) { fn(ids); RefreshData(); } };
                m.Items.Add(item);
            };
            add("▶ Chạy Ẩn (Swarm siêu nhẹ)", ids => { foreach (var id in ids) _fleet.StartAccount(id, true); });
            add("▶ Chạy Hiện (Cửa sổ game)", ids => { foreach (var id in ids) _fleet.StartAccount(id, false); });
            add("■ Dừng tài khoản", ids => { foreach (var id in ids) _fleet.StopAccount(id); });
            add("⏸ Tạm dừng Auto", ids => { foreach (var id in ids) _fleet.SendCommand(id, "pause"); });
            add("▶ Tiếp tục Auto", ids => { foreach (var id in ids) _fleet.SendCommand(id, "resume"); });
            m.Items.Add(new ToolStripSeparator());
            add("Đổi khu vắng ngay", ids => { foreach (var id in ids) _fleet.SendCommand(id, "switch_zone", new Dictionary<string, object> { { "zone_id", -1 } }); });
            add("Về nhà cất đồ SKH", ids => { foreach (var id in ids) _fleet.SendCommand(id, "force_store"); });
            add("Đi bán đồ rác ngay", ids => { foreach (var id in ids) _fleet.SendCommand(id, "force_sell"); });
            m.Items.Add(new ToolStripSeparator());
            add("Bật/Tắt Màn đen VPS", ids => { foreach (var id in ids) _fleet.SendCommand(id, "toggle_black_screen"); });
            add("Ẩn/Hiện hình Quái", ids => { foreach (var id in ids) _fleet.SendCommand(id, "toggle_mob_graphics"); });
            add("Ẩn/Hiện Nhân vật", ids => { foreach (var id in ids) _fleet.SendCommand(id, "toggle_char_graphics"); });
            add("Bật/Tắt Xóa Anim đánh", ids => { foreach (var id in ids) _fleet.SendCommand(id, "toggle_fast_attack"); });
            add("Bật/Tắt Hành trang ngang", ids => { foreach (var id in ids) _fleet.SendCommand(id, "toggle_horizontal_inventory"); });
            add("Xả RAM tiến trình", ids => { foreach (var id in ids) _fleet.SendCommand(id, "trim_memory"); });
            add("Đưa cửa sổ lên trên", ids => _fleet.FocusAccountWindow(ids[0]));
            m.Items.Add(new ToolStripSeparator());
            add("Soi chi tiết (X-Ray)", ids => OpenDetailById(ids[0]));
            add("Sửa tài khoản...", ids => EditAccountById(ids[0]));
            add("Đánh dấu Xong / Chưa xong", ids =>
            {
                foreach (var id in ids)
                {
                    var a = _fleet.Store.GetAccount(id);
                    if (a != null) _fleet.Store.MarkAccountDone(id, !a.Done, a.Done ? "" : "Đánh dấu thủ công");
                }
            });
            add("Xóa tài khoản...", ids => DeleteSelected());
            return m;
        }

        private void ToggleAuto(string mode)
        {
            if (_fleet.AutoRunning) _fleet.StopAutoRun(); else _fleet.StartAutoRun(mode);
            RefreshData();
        }

        public void RefreshData(List<AccountRowView> preloaded = null)
        {
            _lastRows = preloaded ?? _fleet.GetRows();
            bool auto = _fleet.AutoRunning;
            _btnAutoHidden.Text = auto ? "⏸ Tắt Xoay vòng" : "▶ Chạy Ẩn (Swarm)";
            _btnAutoHidden.BackColor = auto ? Theme.AccentAmber : Theme.AccentGreen;

            var svs = _fleet.Store.GetServers();
            string svHash = string.Join(",", svs.Select(s => s.Id));
            if (svHash != _lastServerHash)
            {
                _lastServerHash = svHash;
                string prev = _cbServer.SelectedItem != null ? _cbServer.SelectedItem.ToString() : "Tất cả SV";
                _cbServer.Items.Clear();
                _cbServer.Items.Add("Tất cả SV");
                foreach (var s in svs) _cbServer.Items.Add(s.Name);
                int idx = _cbServer.Items.IndexOf(prev);
                _cbServer.SelectedIndex = idx >= 0 ? idx : 0;
            }
            RenderRows();
        }

        private void RenderRows()
        {
            bool privacy = _fleet.Store.GetSettings().PrivacyMode;
            string q = (_txtSearch.Text ?? "").Trim().ToLowerInvariant();
            int stFilter = _cbStatus.SelectedIndex;
            string svFilter = _cbServer.SelectedIndex > 0 ? _cbServer.SelectedItem.ToString() : "";

            var filtered = _lastRows.Where(r =>
            {
                if (stFilter == 1 && !r.Runtime.Running) return false;
                if (stFilter == 2 && r.Runtime.Running) return false;
                if (stFilter == 3 && !r.Account.Done) return false;
                if (stFilter == 4 && r.Runtime.FsmState != "ERROR" && string.IsNullOrEmpty(r.Runtime.LastError)) return false;
                if (!string.IsNullOrEmpty(svFilter) && r.ServerName != svFilter) return false;
                if (q.Length > 0)
                {
                    bool hit = (r.Account.Username ?? "").ToLowerInvariant().Contains(q)
                        || (r.Runtime.CharName ?? "").ToLowerInvariant().Contains(q)
                        || (r.Account.Tag ?? "").ToLowerInvariant().Contains(q)
                        || (r.Account.Note ?? "").ToLowerInvariant().Contains(q);
                    if (!hit) return false;
                }
                return true;
            }).ToList();

            _lblCount.Text = filtered.Count + "/" + _lastRows.Count + " acc";
            var selIds = new HashSet<string>(SelectedIds());
            int firstScroll = _grid.FirstDisplayedScrollingRowIndex;

            _grid.SuspendLayout();
            while (_grid.Rows.Count > filtered.Count) _grid.Rows.RemoveAt(_grid.Rows.Count - 1);
            while (_grid.Rows.Count < filtered.Count) _grid.Rows.Add();

            for (int i = 0; i < filtered.Count; i++)
            {
                var r = filtered[i];
                var rt = r.Runtime;
                var row = _grid.Rows[i];
                row.Tag = r.Account.Id;

                string dispUser = privacy ? ("Acc #" + (i + 1)) : r.Account.Username;
                if (!string.IsNullOrEmpty(r.Account.Tag)) dispUser = "[" + r.Account.Tag + "] " + dispUser;
                string charTxt = string.IsNullOrEmpty(rt.CharName) ? "-" : (privacy ? "***" : rt.CharName) + (string.IsNullOrEmpty(rt.Planet) ? "" : " (" + rt.Planet + ")");
                string mapTxt = rt.MapId >= 0 ? string.Format("M{0} K{1}{2}", rt.MapId, rt.ZoneId, rt.InPrivateMap ? " [R]" : "") : "-";
                string statsTxt = rt.Connected ? string.Format("{0} · {1} · {2}+{3}", TimeUtil.FormatShort(rt.Power), TimeUtil.FormatShort(rt.Gold), rt.Gem, rt.GemLock) : "-";
                string buffTxt = rt.Connected
                    ? string.Format("{0} · {1} · {2}%", rt.HasTDLTActive ? "TDLT " + rt.TDLTMinutes + "p" : "Thường", rt.IsNewMember ? "Mầm" : "Hết", rt.LuckPercent)
                    : "-";
                string lootTxt = rt.SKHCount + " / " + rt.StarCount;
                string bagTxt = rt.BagMax > 0 ? string.Format("{0}/{1} · {2}/{3}", rt.BagUsed, rt.BagMax, rt.BoxUsed, rt.BoxMax) : "-";
                string stateTxt = "[" + rt.FsmState + "] " + (rt.StatusText ?? "");
                string modeTxt = !rt.Running ? "OFF" : (rt.Headless ? "Ẩn" : ("Hiện " + rt.RamMB + "MB"));

                SetCell(row, 0, (i + 1).ToString());
                SetCell(row, 1, dispUser);
                SetCell(row, 2, charTxt);
                SetCell(row, 3, r.ServerName);
                SetCell(row, 4, r.ProfileName);
                SetCell(row, 5, mapTxt);
                SetCell(row, 6, statsTxt);
                SetCell(row, 7, buffTxt);
                SetCell(row, 8, lootTxt);
                SetCell(row, 9, bagTxt);
                SetCell(row, 10, stateTxt);
                SetCell(row, 11, modeTxt);

                row.Cells[10].Style.ForeColor = Theme.StateColor(rt.FsmState);
                row.Cells[8].Style.ForeColor = rt.SKHCount > 0 ? Theme.AccentAmber : Theme.TextMuted;
                if (selIds.Count > 0) row.Selected = selIds.Contains(r.Account.Id);
            }
            if (_grid.SelectedRows.Count == 0 && _grid.Rows.Count > 0) _grid.Rows[0].Selected = true;
            if (firstScroll >= 0 && firstScroll < _grid.Rows.Count)
            {
                try { _grid.FirstDisplayedScrollingRowIndex = firstScroll; } catch { }
            }
            _grid.ResumeLayout();
        }

        private static void SetCell(DataGridViewRow row, int col, string val)
        {
            if (!Equals(row.Cells[col].Value, val)) row.Cells[col].Value = val;
        }

        private List<string> SelectedIds()
        {
            var ids = new List<string>();
            foreach (DataGridViewRow r in _grid.SelectedRows)
            {
                string id = r.Tag as string;
                if (!string.IsNullOrEmpty(id)) ids.Add(id);
            }
            return ids;
        }

        private void OpenDetailForRow(int rowIdx)
        {
            if (rowIdx < 0 || rowIdx >= _grid.Rows.Count) return;
            string id = _grid.Rows[rowIdx].Tag as string;
            if (!string.IsNullOrEmpty(id)) OpenDetailById(id);
        }

        private void OpenDetailById(string id)
        {
            var row = _lastRows.FirstOrDefault(r => r.Account.Id == id);
            if (row == null) return;
            using (var dlg = new AccountDetailDialog(row)) dlg.ShowDialog(this);
        }

        private void EditAccountById(string id)
        {
            var acc = _fleet.Store.GetAccount(id);
            if (acc == null) return;
            using (var dlg = new EditAccountDialog(_fleet.Store, acc))
            {
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    _fleet.PushAccountUpdate(dlg.Result);
                    RefreshData();
                }
            }
        }

        private void RunBulkAssign()
        {
            var ids = SelectedIds();
            if (ids.Count == 0) { MessageBox.Show(this, "Chọn ít nhất 1 tài khoản trước!", "Thông báo"); return; }
            using (var dlg = new BulkAssignDialog(_fleet.Store, ids.Count))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                foreach (var id in ids)
                {
                    var a = _fleet.Store.GetAccount(id);
                    if (a == null) continue;
                    if (!string.IsNullOrEmpty(dlg.ProfileId)) a.ProfileId = dlg.ProfileId;
                    if (!string.IsNullOrEmpty(dlg.ServerId)) a.ServerId = dlg.ServerId;
                    if (!string.IsNullOrEmpty(dlg.ProxyId)) a.ProxyId = dlg.ProxyId;
                    if (dlg.ChangeMap) a.MapId = dlg.MapId;
                    _fleet.Store.SaveAccount(a);
                    _fleet.PushAccountUpdate(a);
                }
                RefreshData();
            }
        }

        private void DeleteSelected()
        {
            var ids = SelectedIds();
            if (ids.Count == 0) return;
            if (MessageBox.Show(this, "Xóa " + ids.Count + " tài khoản đã chọn?", "Xác nhận", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            foreach (var id in ids) _fleet.StopAccount(id, "Đã xóa");
            _fleet.Store.DeleteAccounts(ids);
            RefreshData();
        }

        private void ExportAccounts()
        {
            using (var sfd = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = "accounts_autoskh.txt" })
            {
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                var sb = new StringBuilder();
                foreach (var a in _fleet.Store.GetAccounts())
                    sb.AppendLine(string.Format("{0}|{1}|{2}", a.Username, a.Password ?? "", a.ServerId));
                File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                MessageBox.Show(this, "Đã xuất ra " + sfd.FileName, "Thành công");
            }
        }
    }
}
