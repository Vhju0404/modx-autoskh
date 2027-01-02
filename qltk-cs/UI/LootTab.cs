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
    public sealed class LootTab : UserControl
    {
        private readonly FleetManager _fleet;
        private readonly Label _lblKpi;
        private readonly DataGridView _gridSets;
        private readonly DataGridView _gridAccs;
        private readonly DataGridView _gridHistory;
        private LootReport _lastReport = new LootReport();

        public LootTab(FleetManager fleet)
        {
            _fleet = fleet;
            Dock = DockStyle.Fill;
            BackColor = Theme.BgCanvas;

            var topBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, BackColor = Theme.BgSurface, Padding = new Padding(10, 6, 10, 4) };
            _lblKpi = Theme.MakeLabel("Tổng SKH: 0 · Đồ Sao: 0 · Bộ đủ 5/5: 0", false, true);
            _lblKpi.ForeColor = Theme.AccentAmber;
            var btnExp = Theme.MakeBtn("Xuất báo cáo SKH", Theme.AccentBlue, 140, 26);
            btnExp.Click += (s, e) => ExportReport();
            topBar.Controls.AddRange(new Control[] { btnExp, _lblKpi });

            var mainSplit = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 4, BackColor = Theme.Border };
            mainSplit.Panel1.BackColor = Theme.BgCanvas;
            mainSplit.Panel2.BackColor = Theme.BgCanvas;

            _gridSets = Theme.MakeGrid();
            AddCol(_gridSets, "set", "Tên Bộ SKH (14 bộ chuẩn)", 190, false);
            AddCol(_gridSets, "pl", "HT", 48, false);
            AddCol(_gridSets, "code", "Áo-Quần-Găng-Giày-Rada", 172, false);
            AddCol(_gridSets, "have", "Đủ món", 72, false);
            AddCol(_gridSets, "full", "Bộ 5/5", 66, false);
            AddCol(_gridSets, "miss", "Còn thiếu", 190, false);
            AddCol(_gridSets, "owners", "Acc đang giữ", 200, true);
            mainSplit.Panel1.Padding = new Padding(8, 6, 8, 4);
            mainSplit.Panel1.Controls.Add(_gridSets);

            var botSplit = new SplitContainer { Dock = DockStyle.Fill, SplitterWidth = 4, BackColor = Theme.Border };
            botSplit.Panel1.Padding = new Padding(8, 4, 4, 8);
            botSplit.Panel2.Padding = new Padding(4, 4, 8, 8);

            Resize += (s, e) =>
            {
                if (mainSplit.Height > 300) mainSplit.SplitterDistance = (int)(mainSplit.Height * 0.62);
                if (botSplit.Width > 300) botSplit.SplitterDistance = botSplit.Width / 2;
            };

            _gridAccs = Theme.MakeGrid();
            AddCol(_gridAccs, "u", "Tài khoản", 145, false);
            AddCol(_gridAccs, "sv", "SV", 68, false);
            AddCol(_gridAccs, "skh", "SKH", 54, false);
            AddCol(_gridAccs, "star", "Sao", 54, false);
            AddCol(_gridAccs, "det", "Chi tiết đồ", 200, true);
            botSplit.Panel1.Controls.Add(_gridAccs);

            _gridHistory = Theme.MakeGrid();
            AddCol(_gridHistory, "t", "Thời gian", 115, false);
            AddCol(_gridHistory, "u", "Tài khoản", 120, false);
            AddCol(_gridHistory, "sv", "SV", 68, false);
            AddCol(_gridHistory, "it", "Vật phẩm SKH rớt", 180, true);
            botSplit.Panel2.Controls.Add(_gridHistory);

            mainSplit.Panel2.Controls.Add(botSplit);
            Controls.Add(mainSplit);
            Controls.Add(topBar);
        }

        private static void AddCol(DataGridView g, string name, string header, int w, bool fill)
        {
            g.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = name, HeaderText = header, SortMode = DataGridViewColumnSortMode.NotSortable,
                AutoSizeMode = fill ? DataGridViewAutoSizeColumnMode.Fill : DataGridViewAutoSizeColumnMode.None,
                Width = w
            });
        }

        public void RefreshData(List<AccountRowView> rows)
        {
            _lastReport = LootAnalyzer.BuildReport(rows);
            _lblKpi.Text = string.Format("Tổng SKH: {0}  ·  Đồ Sao: {1}  ·  Bộ hoàn chỉnh 5/5: {2}", _lastReport.TotalSKH, _lastReport.TotalStars, _lastReport.TotalCompleteSets);

            _gridSets.SuspendLayout();
            while (_gridSets.Rows.Count > _lastReport.GlobalSets.Count) _gridSets.Rows.RemoveAt(_gridSets.Rows.Count - 1);
            while (_gridSets.Rows.Count < _lastReport.GlobalSets.Count) _gridSets.Rows.Add();
            for (int i = 0; i < _lastReport.GlobalSets.Count; i++)
            {
                var sp = _lastReport.GlobalSets[i];
                var r = _gridSets.Rows[i];
                var owners = sp.SlotOwners.SelectMany(kv => kv.Value).Distinct().Take(6);
                r.Cells[0].Value = sp.SetName;
                r.Cells[1].Value = sp.Planet;
                r.Cells[2].Value = sp.Code;
                r.Cells[3].Value = sp.HaveSlots + "/5";
                r.Cells[4].Value = sp.CompleteSets.ToString();
                r.Cells[5].Value = sp.MissingSlots.Count == 0 ? "ĐỦ BỘ!" : string.Join(", ", sp.MissingSlots);
                r.Cells[6].Value = string.Join(", ", owners);
                r.Cells[2].Style.ForeColor = sp.CompleteSets > 0 ? Theme.AccentGreen : (sp.HaveSlots > 0 ? Theme.AccentAmber : Theme.TextMuted);
            }
            _gridSets.ResumeLayout();

            var withLoot = _lastReport.Accounts.Where(a => a.SKHCount > 0 || a.StarCount > 0).ToList();
            _gridAccs.SuspendLayout();
            while (_gridAccs.Rows.Count > withLoot.Count) _gridAccs.Rows.RemoveAt(_gridAccs.Rows.Count - 1);
            while (_gridAccs.Rows.Count < withLoot.Count) _gridAccs.Rows.Add();
            for (int i = 0; i < withLoot.Count; i++)
            {
                var a = withLoot[i];
                var r = _gridAccs.Rows[i];
                r.Cells[0].Value = a.Username;
                r.Cells[1].Value = a.ServerName;
                r.Cells[2].Value = a.SKHCount.ToString();
                r.Cells[3].Value = a.StarCount.ToString();
                r.Cells[4].Value = string.Join(" | ", a.Items.Take(6).Select(it => it.IsSKH ? ("[" + it.SetName + "] " + it.Slot) : (it.Name + " " + it.Stars + "★")));
            }
            _gridAccs.ResumeLayout();

            var hist = _fleet.Store.GetLootHistory().Take(120).ToList();
            _gridHistory.SuspendLayout();
            while (_gridHistory.Rows.Count > hist.Count) _gridHistory.Rows.RemoveAt(_gridHistory.Rows.Count - 1);
            while (_gridHistory.Rows.Count < hist.Count) _gridHistory.Rows.Add();
            for (int i = 0; i < hist.Count; i++)
            {
                var h = hist[i];
                var dt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(h.FoundAt).AddHours(7);
                var r = _gridHistory.Rows[i];
                r.Cells[0].Value = dt.ToString("dd/MM HH:mm:ss");
                r.Cells[1].Value = h.Username;
                r.Cells[2].Value = h.ServerName;
                r.Cells[3].Value = h.Item != null ? ("[" + h.Item.SetName + "] " + h.Item.Name + " (" + h.Item.Slot + ")") : "";
            }
            _gridHistory.ResumeLayout();
        }

        private void ExportReport()
        {
            using (var sfd = new SaveFileDialog { Filter = "Text (*.txt)|*.txt", FileName = "bao_cao_skh.txt" })
            {
                if (sfd.ShowDialog(this) != DialogResult.OK) return;
                var sb = new StringBuilder();
                sb.AppendLine("=== BÁO CÁO KHO SKH & GHÉP SET ===");
                sb.AppendLine(string.Format("Tổng SKH: {0} | Đồ Sao: {1} | Bộ 5/5: {2}", _lastReport.TotalSKH, _lastReport.TotalStars, _lastReport.TotalCompleteSets));
                foreach (var sp in _lastReport.GlobalSets)
                    sb.AppendLine(string.Format("{0,-24} ({1}) | {2} | {3}/5 | Bộ:{4}", sp.SetName, sp.Planet, sp.Code, sp.HaveSlots, sp.CompleteSets));
                File.WriteAllText(sfd.FileName, sb.ToString(), new UTF8Encoding(true));
                MessageBox.Show(this, "Đã xuất báo cáo SKH!", "Thành công");
            }
        }
    }
}
