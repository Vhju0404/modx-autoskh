using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ModX.AutoSkh.Core;
using ModX.AutoSkh.Engine;

namespace ModX.AutoSkh.UI
{
    public sealed class ProfilesTab : UserControl
    {
        private readonly FleetManager _fleet;
        private readonly ListBox _list;
        private FarmProfile _cur;

        private TextBox _txtName, _txtDesc, _txtPickIds, _txtSellIds, _txtDropIds, _txtSkillSlots;
        private ComboBox _cbMode, _cbZone, _cbTdltId, _cbCharmDur, _cbBoxFull, _cbPace, _cbSkillMode;
        private NumericUpDown _nMapTd, _nMapNm, _nMapXd, _nFixZone, _nMaxPl, _nNoExpSw, _nNoExpRst;
        private NumericUpDown _nTdltMin, _nLuckyQty, _nMinGem, _nBeanHp, _nBeanMp, _nGrape, _nHp, _nKi, _nSd, _nMinStars;
        private NumericUpDown _nGameSpd, _nCharSpd, _nFps;
        private CheckBox _ckTdlt, _ckLucky, _ckTicket, _ckGoldBar, _ckTitle, _ckPetWig, _ckCharm, _ckClanBean, _ckUpPot;
        private CheckBox _ckKeepAllSkh, _ckStore, _ckSell, _ckPickAll;
        private CheckBox _ckBlack, _ckShowMob, _ckShowChar, _ckNoAnim, _ckTeleTdlt, _ckFreeze, _ckHorizInv, _ckHeadless;
        private CheckedListBox _clbSets, _clbCharms;

        private static readonly int[] CharmIds = { 213, 214, 215, 216, 217, 218, 219, 671, 672 };
        private static readonly string[] CharmNames = { "213 Trí Tuệ", "214 Mạnh Mẽ", "215 Da Trâu", "216 Oai Hùng", "217 Bất Tử", "218 Dẻo Dai", "219 Thu Hút", "671 Trí Tuệ x3", "672 Trí Tuệ x4" };

        public ProfilesTab(FleetManager fleet)
        {
            _fleet = fleet;
            Dock = DockStyle.Fill;
            BackColor = Theme.BgCanvas;

            var leftPanel = new Panel { Dock = DockStyle.Left, Width = 258, BackColor = Theme.BgSurface, Padding = new Padding(4, 4, 4, 4) };
            var leftBtns = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, BackColor = Theme.BgSurface, Padding = new Padding(4, 5, 4, 4), WrapContents = false };
            var btnNew = Theme.MakeBtn("+ Mới", Theme.AccentBlue, 66, 26);
            var btnDup = Theme.MakeBtn("Nhân bản", Theme.BgCard, 92, 26);
            var btnDel = Theme.MakeBtn("Xóa", Theme.AccentRed, 58, 26);
            btnNew.Click += (s, e) => CreateProfile(false);
            btnDup.Click += (s, e) => CreateProfile(true);
            btnDel.Click += (s, e) => DeleteSelectedProfile();
            leftBtns.Controls.AddRange(new Control[] { btnNew, btnDup, btnDel });

            _list = new ListBox
            {
                Dock = DockStyle.Fill, BackColor = Theme.BgSurface, ForeColor = Theme.TextPrimary,
                BorderStyle = BorderStyle.None, Font = Theme.FontUi, ItemHeight = 28, DrawMode = DrawMode.OwnerDrawFixed
            };
            _list.DrawItem += DrawListItem;
            _list.SelectedIndexChanged += (s, e) => LoadSelected();
            leftPanel.Controls.Add(_list);
            leftPanel.Controls.Add(leftBtns);

            var rightPanel = new Panel { Dock = DockStyle.Fill, BackColor = Theme.BgCanvas };
            var rightBar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 40, BackColor = Theme.BgSurface, Padding = new Padding(10, 6, 10, 4) };
            var btnSave = Theme.MakeBtn("Lưu & Đẩy Live tới các tab đang chạy", Theme.AccentGreen, 280, 28);
            btnSave.Click += (s, e) => SaveCurrent();
            rightBar.Controls.Add(btnSave);

            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(8, 6, 18, 12), BackColor = Theme.BgCanvas };
            scroll.Controls.Add(BuildEditorLayout());
            rightPanel.Controls.Add(scroll);
            rightPanel.Controls.Add(rightBar);
            Controls.Add(rightPanel);
            Controls.Add(leftPanel);

            ReloadList(null);
        }

        private void DrawListItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            using (var bg = new SolidBrush(sel ? Theme.AccentBlue : Theme.BgSurface)) e.Graphics.FillRectangle(bg, e.Bounds);
            string txt = _list.Items[e.Index].ToString();
            TextRenderer.DrawText(e.Graphics, txt, sel ? Theme.FontBold : Theme.FontUi,
                new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height),
                Theme.TextPrimary, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        private TableLayoutPanel BuildEditorLayout()
        {
            var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2, RowCount = 2, BackColor = Theme.BgCanvas };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.Controls.Add(BuildGeneralGroup(), 0, 0);
            root.Controls.Add(BuildBuffGroup(), 1, 0);
            root.Controls.Add(BuildLootGroup(), 0, 1);
            root.Controls.Add(BuildPerfGroup(), 1, 1);
            return root;
        }

        private GroupBox BuildGeneralGroup()
        {
            var g = Theme.MakeGroup("1. Chế độ Farm, Map & Khu"); g.Dock = DockStyle.Fill;
            var t = NewFormTable();
            _txtName = Theme.MakeTextBox(240); _txtDesc = Theme.MakeTextBox(240);
            _cbMode = Theme.MakeCombo(240); _cbMode.Items.AddRange(new object[] { "sp_tdlt", "sp_normal", "up_pet", "private_ticket" });
            _nMapTd = Theme.MakeNum(0, 200, 1, 56); _nMapNm = Theme.MakeNum(0, 200, 8, 56); _nMapXd = Theme.MakeNum(0, 200, 15, 56);
            var mFlow = RowFlow(Theme.MakeLabel("TĐ:", true), _nMapTd, Theme.MakeLabel("NM:", true), _nMapNm, Theme.MakeLabel("XD:", true), _nMapXd);
            _cbZone = Theme.MakeCombo(100); _cbZone.Items.AddRange(new object[] { "empty", "fixed" });
            _nFixZone = Theme.MakeNum(0, 99, 0, 56); _nMaxPl = Theme.MakeNum(0, 30, 3, 56);
            var zFlow = RowFlow(_cbZone, Theme.MakeLabel("Khu cố định:", true), _nFixZone, Theme.MakeLabel("Đông>=", true), _nMaxPl);
            _nNoExpSw = Theme.MakeNum(0, 600, 35, 65); _nNoExpRst = Theme.MakeNum(40, 1200, 95, 65);
            var eFlow = RowFlow(Theme.MakeLabel("Đổi khu(s):", true), _nNoExpSw, Theme.MakeLabel("Mở lại(s):", true), _nNoExpRst);

            AddF(t, "Tên Profile:", _txtName); AddF(t, "Mô tả:", _txtDesc); AddF(t, "Chế độ Farm:", _cbMode);
            AddF(t, "Map mặc định:", mFlow); AddF(t, "Chiến lược Khu:", zFlow); AddF(t, "Chống treo TN:", eFlow);
            g.Controls.Add(t); return g;
        }

        private GroupBox BuildBuffGroup()
        {
            var g = Theme.MakeGroup("2. Buff, Cửa hàng, Sinh tồn & Up TN"); g.Dock = DockStyle.Fill;
            var t = NewFormTable();
            _ckTdlt = Theme.MakeCheck("Mua TĐLT"); _cbTdltId = Theme.MakeCombo(82); _cbTdltId.Items.AddRange(new object[] { "521", "1523", "1524" });
            _nTdltMin = Theme.MakeNum(0, 9999, 20, 65);
            _ckLucky = Theme.MakeCheck("Cỏ 4 lá (1635)"); _nLuckyQty = Theme.MakeNum(1, 50, 1, 55);
            _ckTicket = Theme.MakeCheck("Mua Vé map riêng"); _ckGoldBar = Theme.MakeCheck("Đổi Thỏi vàng (>=1.5B)");
            _ckTitle = Theme.MakeCheck("Danh hiệu +20% MM"); _ckPetWig = Theme.MakeCheck("Nhích Up Đệ");
            _nMinGem = Theme.MakeNum(0, 99999, 5, 70);
            _ckCharm = Theme.MakeCheck("Bùa Hạt Mít"); _cbCharmDur = Theme.MakeCombo(70); _cbCharmDur.Items.AddRange(new object[] { "1h", "8h", "1m" });
            _clbCharms = new CheckedListBox { Width = 240, Height = 64, BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, CheckOnClick = true, MultiColumn = true, ColumnWidth = 115 };
            foreach (var cn in CharmNames) _clbCharms.Items.Add(cn);

            _nBeanHp = Theme.MakeNum(0, 95, 25, 52); _nBeanMp = Theme.MakeNum(0, 95, 20, 52); _nGrape = Theme.MakeNum(0, 95, 10, 52);
            _ckClanBean = Theme.MakeCheck("Xin đậu bang"); _ckUpPot = Theme.MakeCheck("Auto cộng TN:");
            _nHp = Theme.MakeNum(0, 999999, 0, 68); _nKi = Theme.MakeNum(0, 999999, 0, 68); _nSd = Theme.MakeNum(0, 99999, 0, 62);

            AddF(t, "TĐLT:", RowFlow(_ckTdlt, _cbTdltId, Theme.MakeLabel("Đủ(p):", true), _nTdltMin));
            AddF(t, "Cỏ & Ngọc:", RowFlow(_ckLucky, Theme.MakeLabel("SL:", true), _nLuckyQty, Theme.MakeLabel("Giữ ngọc:", true), _nMinGem));
            AddF(t, "Tự động:", RowFlow(_ckTicket, _ckGoldBar, _ckTitle, _ckPetWig));
            AddF(t, "Bùa:", RowFlow(_ckCharm, _cbCharmDur));
            AddF(t, "Loại Bùa:", _clbCharms);
            AddF(t, "Sinh tồn:", RowFlow(Theme.MakeLabel("HP%:", true), _nBeanHp, Theme.MakeLabel("MP%:", true), _nBeanMp, Theme.MakeLabel("Nho%:", true), _nGrape, _ckClanBean));
            AddF(t, "Cộng TN:", RowFlow(_ckUpPot, Theme.MakeLabel("HP:", true), _nHp, Theme.MakeLabel("KI:", true), _nKi, Theme.MakeLabel("SĐ:", true), _nSd));
            g.Controls.Add(t); return g;
        }

        private GroupBox BuildLootGroup()
        {
            var g = Theme.MakeGroup("3. Lọc Đồ SKH, Đồ Sao, Cất Rương & Vứt/Bán Rác"); g.Dock = DockStyle.Fill;
            var t = NewFormTable();
            _ckKeepAllSkh = Theme.MakeCheck("Giữ tất cả 14 bộ SKH");
            _nMinStars = Theme.MakeNum(0, 8, 3, 56);
            _clbSets = new CheckedListBox { Width = 280, Height = 96, BackColor = Theme.BgInput, ForeColor = Theme.TextPrimary, BorderStyle = BorderStyle.FixedSingle, CheckOnClick = true, MultiColumn = true, ColumnWidth = 135 };
            foreach (var sn in Defaults.AllSkhSetNames()) _clbSets.Items.Add(sn);
            _ckStore = Theme.MakeCheck("Về nhà cất đồ"); _ckSell = Theme.MakeCheck("Bán rác map 24"); _ckPickAll = Theme.MakeCheck("Nhặt tất cả");
            _cbBoxFull = Theme.MakeCombo(160); _cbBoxFull.Items.AddRange(new object[] { "keep_farming", "mark_done_rotate", "stop_at_home" });
            _txtPickIds = Theme.MakeTextBox(260); _txtSellIds = Theme.MakeTextBox(260); _txtDropIds = Theme.MakeTextBox(260);

            AddF(t, "Lọc SKH:", RowFlow(_ckKeepAllSkh, Theme.MakeLabel("Giữ >= Sao:", true), _nMinStars));
            AddF(t, "Bộ SKH chọn:", _clbSets);
            AddF(t, "Túi & Rương:", RowFlow(_ckStore, _ckSell, _ckPickAll));
            AddF(t, "Khi đầy rương:", _cbBoxFull);
            AddF(t, "ID Nhặt thêm:", _txtPickIds);
            AddF(t, "ID Bán rác:", _txtSellIds);
            AddF(t, "ID Vứt rác:", _txtDropIds);
            g.Controls.Add(t); return g;
        }

        private GroupBox BuildPerfGroup()
        {
            var g = Theme.MakeGroup("4. Hiệu năng VPS, Chiến đấu & Hiển thị"); g.Dock = DockStyle.Fill;
            var t = NewFormTable();
            _nGameSpd = Theme.MakeNum(1, 3, 1, 64, 1); _nGameSpd.Increment = 0.5m;
            _nCharSpd = Theme.MakeNum(4, 15, 6, 56);
            _nFps = Theme.MakeNum(8, 60, 15, 56);
            _cbPace = Theme.MakeCombo(110); _cbPace.Items.AddRange(new object[] { "auto", "turbo", "safe_pc" });
            _cbSkillMode = Theme.MakeCombo(120); _cbSkillMode.Items.AddRange(new object[] { "punch_only", "melee_only", "auto_all", "slots" });
            _txtSkillSlots = Theme.MakeTextBox(95);
            _ckHeadless = Theme.MakeCheck("Mặc định Treo Ẩn (Rust Swarm 0 cửa sổ)");
            _ckBlack = Theme.MakeCheck("Màn đen VPS"); _ckShowMob = Theme.MakeCheck("Hiện Quái"); _ckShowChar = Theme.MakeCheck("Hiện NV/NPC");
            _ckNoAnim = Theme.MakeCheck("Xóa Anim đánh"); _ckTeleTdlt = Theme.MakeCheck("Dịch tới quái (TĐLT)");
            _ckFreeze = Theme.MakeCheck("Đóng băng quái"); _ckHorizInv = Theme.MakeCheck("Hành trang ngang");

            AddF(t, "Tốc độ / FPS:", RowFlow(Theme.MakeLabel("Speed:", true), _nGameSpd, Theme.MakeLabel("Chạy:", true), _nCharSpd, Theme.MakeLabel("FPS:", true), _nFps));
            AddF(t, "Nhịp đánh:", RowFlow(_cbPace, Theme.MakeLabel("Skill:", true), _cbSkillMode, Theme.MakeLabel("Ô:", true), _txtSkillSlots));
            AddF(t, "Tối ưu VPS:", _ckHeadless);
            AddF(t, "Đồ họa:", RowFlow(_ckBlack, _ckShowMob, _ckShowChar));
            AddF(t, "Chiến đấu:", RowFlow(_ckNoAnim, _ckTeleTdlt, _ckFreeze, _ckHorizInv));
            g.Controls.Add(t); return g;
        }

        private static TableLayoutPanel NewFormTable()
        {
            var t = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 2 };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            return t;
        }

        private static void AddF(TableLayoutPanel t, string lbl, Control c)
        {
            int r = t.RowCount++; t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(Theme.MakeLabel(lbl, true), 0, r);
            t.Controls.Add(c, 1, r);
        }

        private static FlowLayoutPanel RowFlow(params Control[] ctrls)
        {
            var f = new FlowLayoutPanel { AutoSize = true, WrapContents = true, Margin = new Padding(0) };
            f.Controls.AddRange(ctrls);
            return f;
        }

        public void ReloadList(string selectId)
        {
            var list = _fleet.Store.GetProfiles();
            _list.Items.Clear();
            int selIdx = 0;
            for (int i = 0; i < list.Count; i++)
            {
                _list.Items.Add(list[i].Name + " [" + list[i].FarmMode + "]");
                if (list[i].Id == selectId) selIdx = i;
            }
            if (_list.Items.Count > 0) _list.SelectedIndex = selIdx;
        }

        private void LoadSelected()
        {
            var list = _fleet.Store.GetProfiles();
            if (_list.SelectedIndex < 0 || _list.SelectedIndex >= list.Count) return;
            _cur = list[_list.SelectedIndex].Clone();
            _txtName.Text = _cur.Name; _txtDesc.Text = _cur.Description ?? "";
            _cbMode.SelectedItem = _cbMode.Items.Contains(_cur.FarmMode) ? _cur.FarmMode : "sp_tdlt";
            _nMapTd.Value = Clamp(_nMapTd, _cur.DefaultMapTD); _nMapNm.Value = Clamp(_nMapNm, _cur.DefaultMapNM); _nMapXd.Value = Clamp(_nMapXd, _cur.DefaultMapXD);
            _cbZone.SelectedItem = _cbZone.Items.Contains(_cur.ZoneStrategy) ? _cur.ZoneStrategy : "empty";
            _nFixZone.Value = Clamp(_nFixZone, _cur.FixedZoneId); _nMaxPl.Value = Clamp(_nMaxPl, _cur.MaxPlayersInZone);
            _nNoExpSw.Value = Clamp(_nNoExpSw, _cur.NoExpSwitchSec); _nNoExpRst.Value = Clamp(_nNoExpRst, _cur.NoExpRestartSec);

            _ckTdlt.Checked = _cur.AutoBuyTDLT;
            _cbTdltId.SelectedItem = _cbTdltId.Items.Contains(_cur.TDLTItemId.ToString()) ? _cur.TDLTItemId.ToString() : "521";
            _nTdltMin.Value = Clamp(_nTdltMin, _cur.TDLTMinMinutes);
            _ckLucky.Checked = _cur.AutoBuyLuckyGrass; _nLuckyQty.Value = Clamp(_nLuckyQty, _cur.LuckyGrassQty);
            _ckTicket.Checked = _cur.AutoBuyPrivateTicket; _ckGoldBar.Checked = _cur.AutoBuyGoldBar;
            _ckTitle.Checked = _cur.AutoGetTitle; _ckPetWig.Checked = _cur.PetWiggle;
            _nMinGem.Value = Clamp(_nMinGem, _cur.MinGemKeep);
            _ckCharm.Checked = _cur.AutoBuyCharm; _cbCharmDur.SelectedItem = _cbCharmDur.Items.Contains(_cur.CharmDuration) ? _cur.CharmDuration : "1h";
            for (int i = 0; i < CharmIds.Length; i++) _clbCharms.SetItemChecked(i, _cur.CharmIds.Contains(CharmIds[i]));
            _nBeanHp.Value = Clamp(_nBeanHp, _cur.AutoBeanHP); _nBeanMp.Value = Clamp(_nBeanMp, _cur.AutoBeanMP);
            _nGrape.Value = Clamp(_nGrape, _cur.AutoPurpleGrape); _ckClanBean.Checked = _cur.AutoAskClanBean;
            _ckUpPot.Checked = _cur.AutoUpPotential; _nHp.Value = Clamp(_nHp, _cur.TargetHP); _nKi.Value = Clamp(_nKi, _cur.TargetKI); _nSd.Value = Clamp(_nSd, _cur.TargetSD);

            _ckKeepAllSkh.Checked = _cur.KeepAllSKH; _nMinStars.Value = Clamp(_nMinStars, _cur.MinKeepStars);
            for (int i = 0; i < _clbSets.Items.Count; i++)
                _clbSets.SetItemChecked(i, _cur.KeepSKHSets.Any(x => string.Equals(x, _clbSets.Items[i].ToString(), StringComparison.OrdinalIgnoreCase)));
            _ckStore.Checked = _cur.AutoStoreHouse; _ckSell.Checked = _cur.AutoSellTrash; _ckPickAll.Checked = _cur.PickAll;
            _cbBoxFull.SelectedItem = _cbBoxFull.Items.Contains(_cur.OnBoxFull) ? _cur.OnBoxFull : "keep_farming";
            _txtPickIds.Text = string.Join(", ", _cur.PickItemIds);
            _txtSellIds.Text = string.Join(", ", _cur.SellItemIds);
            _txtDropIds.Text = string.Join(", ", _cur.DropItemIds);

            _nGameSpd.Value = Clamp(_nGameSpd, (decimal)_cur.GameSpeed); _nCharSpd.Value = Clamp(_nCharSpd, _cur.CharSpeed); _nFps.Value = Clamp(_nFps, _cur.TargetFPS);
            _cbPace.SelectedItem = _cbPace.Items.Contains(_cur.AttackPaceMode) ? _cur.AttackPaceMode : "auto";
            _cbSkillMode.SelectedItem = _cbSkillMode.Items.Contains(_cur.AttackSkillMode) ? _cur.AttackSkillMode : "punch_only";
            _txtSkillSlots.Text = string.Join(",", _cur.AttackSkillSlots);
            _ckHeadless.Checked = _cur.HeadlessMode; _ckBlack.Checked = _cur.BlackScreenVPS;
            _ckShowMob.Checked = _cur.ShowMobGraphics; _ckShowChar.Checked = _cur.ShowCharGraphics;
            _ckNoAnim.Checked = _cur.FastAttackNoAnim; _ckTeleTdlt.Checked = _cur.TeleToMobTDLT;
            _ckFreeze.Checked = _cur.FreezeMobs; _ckHorizInv.Checked = _cur.HorizontalInventory;
        }

        private void SaveCurrent()
        {
            if (_cur == null) return;
            _cur.Name = string.IsNullOrWhiteSpace(_txtName.Text) ? "Profile SKH" : _txtName.Text.Trim();
            _cur.Description = _txtDesc.Text.Trim();
            _cur.FarmMode = _cbMode.SelectedItem.ToString();
            _cur.DefaultMapTD = (int)_nMapTd.Value; _cur.DefaultMapNM = (int)_nMapNm.Value; _cur.DefaultMapXD = (int)_nMapXd.Value;
            _cur.ZoneStrategy = _cbZone.SelectedItem.ToString(); _cur.FixedZoneId = (int)_nFixZone.Value; _cur.MaxPlayersInZone = (int)_nMaxPl.Value;
            _cur.NoExpSwitchSec = (int)_nNoExpSw.Value; _cur.NoExpRestartSec = (int)_nNoExpRst.Value;
            _cur.AutoBuyTDLT = _ckTdlt.Checked; _cur.TDLTItemId = int.Parse(_cbTdltId.SelectedItem.ToString()); _cur.TDLTMinMinutes = (int)_nTdltMin.Value;
            _cur.AutoBuyLuckyGrass = _ckLucky.Checked; _cur.LuckyGrassQty = (int)_nLuckyQty.Value;
            _cur.AutoBuyPrivateTicket = _ckTicket.Checked; _cur.AutoBuyGoldBar = _ckGoldBar.Checked;
            _cur.AutoGetTitle = _ckTitle.Checked; _cur.PetWiggle = _ckPetWig.Checked; _cur.MinGemKeep = (int)_nMinGem.Value;
            _cur.AutoBuyCharm = _ckCharm.Checked; _cur.CharmDuration = _cbCharmDur.SelectedItem.ToString();
            _cur.CharmIds = new List<int>();
            for (int i = 0; i < CharmIds.Length; i++) if (_clbCharms.GetItemChecked(i)) _cur.CharmIds.Add(CharmIds[i]);
            _cur.AutoBeanHP = (int)_nBeanHp.Value; _cur.AutoBeanMP = (int)_nBeanMp.Value; _cur.AutoPurpleGrape = (int)_nGrape.Value;
            _cur.AutoAskClanBean = _ckClanBean.Checked; _cur.AutoUpPotential = _ckUpPot.Checked;
            _cur.TargetHP = (int)_nHp.Value; _cur.TargetKI = (int)_nKi.Value; _cur.TargetSD = (int)_nSd.Value;
            _cur.KeepAllSKH = _ckKeepAllSkh.Checked; _cur.MinKeepStars = (int)_nMinStars.Value;
            _cur.KeepSKHSets = new List<string>();
            for (int i = 0; i < _clbSets.Items.Count; i++) if (_clbSets.GetItemChecked(i)) _cur.KeepSKHSets.Add(_clbSets.Items[i].ToString());
            _cur.AutoStoreHouse = _ckStore.Checked; _cur.AutoSellTrash = _ckSell.Checked; _cur.PickAll = _ckPickAll.Checked;
            _cur.OnBoxFull = _cbBoxFull.SelectedItem.ToString();
            _cur.PickItemIds = ParseIntList(_txtPickIds.Text); _cur.SellItemIds = ParseIntList(_txtSellIds.Text); _cur.DropItemIds = ParseIntList(_txtDropIds.Text);
            _cur.GameSpeed = (double)_nGameSpd.Value; _cur.CharSpeed = (int)_nCharSpd.Value; _cur.TargetFPS = (int)_nFps.Value;
            _cur.AttackPaceMode = _cbPace.SelectedItem.ToString(); _cur.AttackSkillMode = _cbSkillMode.SelectedItem.ToString();
            _cur.AttackSkillSlots = ParseIntList(_txtSkillSlots.Text);
            _cur.HeadlessMode = _ckHeadless.Checked; _cur.BlackScreenVPS = _ckBlack.Checked;
            _cur.ShowMobGraphics = _ckShowMob.Checked; _cur.ShowCharGraphics = _ckShowChar.Checked;
            _cur.FastAttackNoAnim = _ckNoAnim.Checked; _cur.TeleToMobTDLT = _ckTeleTdlt.Checked;
            _cur.FreezeMobs = _ckFreeze.Checked; _cur.HorizontalInventory = _ckHorizInv.Checked;

            var saved = _fleet.Store.SaveProfile(_cur);
            _fleet.BroadcastProfile(saved);
            ReloadList(saved.Id);
            MessageBox.Show(this, "Đã lưu Profile [" + saved.Name + "] và đồng bộ tới các tab đang chạy!", "Thành công");
        }

        private void CreateProfile(bool duplicate)
        {
            var np = (duplicate && _cur != null) ? _cur.Clone() : Defaults.DefaultFarmProfiles()[0].Clone();
            np.Id = "";
            np.Name = duplicate ? (_cur.Name + " (Bản sao)") : "Profile Mới";
            var saved = _fleet.Store.SaveProfile(np);
            ReloadList(saved.Id);
        }

        private void DeleteSelectedProfile()
        {
            if (_cur == null) return;
            if (MessageBox.Show(this, "Xóa Profile [" + _cur.Name + "]?", "Xác nhận", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            if (!_fleet.Store.DeleteProfile(_cur.Id)) MessageBox.Show(this, "Cần giữ lại ít nhất 1 Profile!", "Thông báo");
            else ReloadList(null);
        }

        private static decimal Clamp(NumericUpDown n, decimal v) { return Math.Max(n.Minimum, Math.Min(n.Maximum, v)); }

        private static List<int> ParseIntList(string raw)
        {
            var res = new List<int>();
            foreach (var p in (raw ?? "").Split(new[] { ',', ';', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int v; if (int.TryParse(p.Trim(), out v) && !res.Contains(v)) res.Add(v);
            }
            return res;
        }
    }
}
