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
    public sealed class ProxyTab : UserControl
    {
        private readonly FleetManager _fleet;
        private readonly TextBox _txtImport;
        private readonly ComboBox _cbDefType;
        private readonly ComboBox _cbTargetSv;
        private readonly Button _btnCheckAll;
        private readonly Label _lblStatus;
        private readonly DataGridView _grid;
        private volatile bool _checking;

        public ProxyTab(FleetManager fleet)
        {
            _fleet = fleet;
            Dock = DockStyle.Fill;
            BackColor = Theme.BgCanvas;

            var topBox = new Panel { Dock = DockStyle.Top, Height = 112, BackColor = Theme.BgSurface, Padding = new Padding(10, 8, 10, 6) };
            _txtImport = Theme.MakeTextBox(480, true);
            _txtImport.Dock = DockStyle.Fill;
            _txtImport.Font = Theme.FontMono;
            _txtImport.ScrollBars = ScrollBars.Vertical;

            var rightBtns = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 330, BackColor = Theme.BgSurface, Padding = new Padding(8, 0, 0, 0) };
            _cbDefType = Theme.MakeCombo(90); _cbDefType.Items.AddRange(new object[] { "http", "socks5" }); _cbDefType.SelectedIndex = 0;
            var btnAdd = Theme.MakeBtn("+ Nạp danh sách Proxy", Theme.AccentBlue, 195, 28);
            btnAdd.Click += (s, e) => ImportProxies();

            _cbTargetSv = Theme.MakeCombo(135);
            foreach (var s in _fleet.Store.GetServers()) _cbTargetSv.Items.Add(s.Name);
            if (_cbTargetSv.Items.Count > 0) _cbTargetSv.SelectedIndex = 0;
            _btnCheckAll = Theme.MakeBtn("Check tất cả (16 luồng)", Theme.AccentGreen, 165, 28);
            _btnCheckAll.Click += (s, e) => CheckAll();

            var btnDelDie = Theme.MakeBtn("Xóa Proxy DIE", Theme.AccentAmber, 130, 26);
            var btnDelSel = Theme.MakeBtn("Xóa đã chọn", Theme.AccentRed, 110, 26);
            btnDelDie.Click += (s, e) => DeleteDead();
            btnDelSel.Click += (s, e) => DeleteSelected();
            _lblStatus = Theme.MakeLabel("Dán ip:port hoặc ip:port:user:pass hoặc http:// / socks5://", true);

            rightBtns.Controls.AddRange(new Control[] { _cbDefType, btnAdd, _cbTargetSv, _btnCheckAll, btnDelDie, btnDelSel });
            topBox.Controls.Add(_txtImport);
            topBox.Controls.Add(rightBtns);

            var statusBar = new Panel { Dock = DockStyle.Top, Height = 26, BackColor = Theme.BgCanvas, Padding = new Padding(10, 3, 10, 0) };
            statusBar.Controls.Add(_lblStatus);

            _grid = Theme.MakeGrid();
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "stt", HeaderText = "#", Width = 40, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "type", HeaderText = "Loại", Width = 68, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "host", HeaderText = "Host : Port", Width = 210, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "user", HeaderText = "Tài khoản Proxy", Width = 180, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "st", HeaderText = "Trạng thái", Width = 95, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ping", HeaderText = "Ping", Width = 80, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "raw", HeaderText = "Chuỗi gốc", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

            var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(10, 4, 10, 8) };
            wrap.Controls.Add(_grid);
            Controls.AddRange(new Control[] { wrap, statusBar, topBox });

            RefreshData();
        }

        public void RefreshData()
        {
            var list = _fleet.Store.GetProxies();
            _grid.SuspendLayout();
            _grid.Rows.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i];
                int idx = _grid.Rows.Add(i + 1, p.Type.ToUpperInvariant(), p.Host + ":" + p.Port, p.Username ?? "", p.Status.ToUpperInvariant(), p.PingMs > 0 ? p.PingMs + "ms" : "-", p.Raw);
                _grid.Rows[idx].Tag = p.Id;
                _grid.Rows[idx].Cells[4].Style.ForeColor = p.Status == "live" ? Theme.AccentGreen : (p.Status == "die" ? Theme.AccentRed : Theme.TextMuted);
            }
            _grid.ResumeLayout();
            int live = list.Count(p => p.Status == "live");
            int die = list.Count(p => p.Status == "die");
            if (!_checking) _lblStatus.Text = string.Format("Tổng {0} proxy · LIVE: {1} · DIE: {2}", list.Count, live, die);
        }

        private void ImportProxies()
        {
            string defType = _cbDefType.SelectedItem.ToString();
            var list = _fleet.Store.GetProxies();
            int added = 0;
            foreach (var raw in (_txtImport.Text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                ProxyItem px; bool exp; string err;
                if (ProxyUtil.TryParseLine(raw, defType, out px, out exp, out err))
                {
                    if (!list.Any(x => x.Host == px.Host && x.Port == px.Port && x.Username == px.Username))
                    {
                        list.Add(px);
                        added++;
                    }
                }
            }
            _fleet.Store.SaveProxies(list);
            _txtImport.Clear();
            RefreshData();
            _lblStatus.Text = "Đã nạp thêm " + added + " proxy mới!";
        }

        private void CheckAll()
        {
            if (_checking) return;
            var list = _fleet.Store.GetProxies();
            if (list.Count == 0) return;
            var svs = _fleet.Store.GetServers();
            var sv = svs[Math.Max(0, _cbTargetSv.SelectedIndex)];
            _checking = true;
            _btnCheckAll.Enabled = false;
            _lblStatus.Text = "Đang check " + list.Count + " proxy tới " + sv.Name + "...";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                ProxyUtil.CheckBatch(list, sv.Host, sv.Port, 16, (done, total) =>
                {
                    if (!IsDisposed) BeginInvoke((Action)(() => _lblStatus.Text = string.Format("Đang check {0}/{1} proxy ({2})...", done, total, sv.Name)));
                });
                _fleet.Store.SaveProxies(list);
                _checking = false;
                if (!IsDisposed) BeginInvoke((Action)(() => { _btnCheckAll.Enabled = true; RefreshData(); }));
            });
        }

        private void DeleteDead()
        {
            var list = _fleet.Store.GetProxies();
            int rem = list.RemoveAll(p => p.Status == "die");
            _fleet.Store.SaveProxies(list);
            RefreshData();
            _lblStatus.Text = "Đã xóa " + rem + " proxy DIE.";
        }

        private void DeleteSelected()
        {
            var ids = new HashSet<string>();
            foreach (DataGridViewRow r in _grid.SelectedRows) { string id = r.Tag as string; if (!string.IsNullOrEmpty(id)) ids.Add(id); }
            if (ids.Count == 0) return;
            var list = _fleet.Store.GetProxies();
            list.RemoveAll(p => ids.Contains(p.Id));
            _fleet.Store.SaveProxies(list);
            RefreshData();
        }
    }
}
