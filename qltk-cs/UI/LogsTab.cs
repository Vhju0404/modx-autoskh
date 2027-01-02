using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ModX.AutoSkh.Engine;

namespace ModX.AutoSkh.UI
{
    public sealed class LogsTab : UserControl
    {
        private readonly FleetManager _fleet;
        private readonly ComboBox _cbLevel;
        private readonly TextBox _txtSearch;
        private readonly DataGridView _grid;

        public LogsTab(FleetManager fleet)
        {
            _fleet = fleet;
            Dock = DockStyle.Fill;
            BackColor = Theme.BgCanvas;

            var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, BackColor = Theme.BgSurface, Padding = new Padding(8, 5, 8, 4) };
            _cbLevel = Theme.MakeCombo(110);
            _cbLevel.Items.AddRange(new object[] { "Tất cả", "INFO", "LOOT", "WARN", "ERROR" });
            _cbLevel.SelectedIndex = 0;
            _cbLevel.SelectedIndexChanged += (s, e) => RefreshData();

            _txtSearch = Theme.MakeTextBox(220);
            _txtSearch.TextChanged += (s, e) => RefreshData();

            var btnClear = Theme.MakeBtn("Xóa nhật ký", Theme.BgCard, 100, 26);
            btnClear.Click += (s, e) => { _fleet.ClearLogs(); RefreshData(); };
            var btnOpenData = Theme.MakeBtn("Mở thư mục data/", Theme.AccentBlue, 135, 26);
            btnOpenData.Click += (s, e) => { try { Process.Start("explorer.exe", _fleet.Store.DataDir); } catch { } };

            bar.Controls.AddRange(new Control[] { Theme.MakeLabel("Mức:", true), _cbLevel, Theme.MakeLabel("Lọc:", true), _txtSearch, btnClear, btnOpenData });

            _grid = Theme.MakeGrid();
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "t", HeaderText = "Giờ (VN)", Width = 78, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "lv", HeaderText = "Mức", Width = 66, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "acc", HeaderText = "Tài khoản", Width = 155, AutoSizeMode = DataGridViewAutoSizeColumnMode.None });
            _grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "msg", HeaderText = "Nội dung sự kiện", AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill });

            var wrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(8, 4, 8, 8) };
            wrap.Controls.Add(_grid);
            Controls.AddRange(new Control[] { wrap, bar });
        }

        public void RefreshData()
        {
            string lv = _cbLevel.SelectedIndex > 0 ? _cbLevel.SelectedItem.ToString() : "";
            string q = (_txtSearch.Text ?? "").Trim().ToLowerInvariant();
            var list = _fleet.GetLogs(300).Where(e =>
            {
                if (lv.Length > 0 && !string.Equals(e.Level, lv, StringComparison.OrdinalIgnoreCase)) return false;
                if (q.Length > 0 && !(e.Account ?? "").ToLowerInvariant().Contains(q) && !(e.Message ?? "").ToLowerInvariant().Contains(q)) return false;
                return true;
            }).ToList();

            _grid.SuspendLayout();
            while (_grid.Rows.Count > list.Count) _grid.Rows.RemoveAt(_grid.Rows.Count - 1);
            while (_grid.Rows.Count < list.Count) _grid.Rows.Add();
            for (int i = 0; i < list.Count; i++)
            {
                var l = list[i];
                var r = _grid.Rows[i];
                r.Cells[0].Value = l.Time;
                r.Cells[1].Value = l.Level;
                r.Cells[2].Value = l.Account;
                r.Cells[3].Value = l.Message;
                Color c = Theme.TextPrimary;
                if (l.Level == "LOOT") c = Theme.AccentAmber;
                else if (l.Level == "WARN") c = Color.FromArgb(251, 191, 36);
                else if (l.Level == "ERROR") c = Theme.AccentRed;
                else c = Theme.AccentCyan;
                r.Cells[1].Style.ForeColor = c;
            }
            _grid.ResumeLayout();
        }
    }
}
