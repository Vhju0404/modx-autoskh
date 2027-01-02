using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using ModX.AutoSkh.Core;
using ModX.AutoSkh.Engine;

namespace ModX.AutoSkh.UI
{
    public sealed class MainForm : Form
    {
        private readonly FleetManager _fleet;
        private readonly DarkTabControl _tabs;
        private readonly AccountsTab _accountsTab;
        private readonly ProfilesTab _profilesTab;
        private readonly LootTab _lootTab;
        private readonly ProxyTab _proxyTab;
        private readonly SettingsTab _settingsTab;
        private readonly LogsTab _logsTab;
        private readonly Panel _header;
        private readonly Label _lblKpiMain;
        private readonly Label _lblKpiRam;
        private readonly Button _btnUpdate;
        private readonly Panel _maintBar;
        private readonly Label _lblMaint;
        private readonly Button _btnResumeMaint;
        private readonly System.Windows.Forms.Timer _refreshTimer;
        private readonly NotifyIcon _tray;
        private UpdateCheckResult _latestUpdate;
        private bool _forceExit;

        public MainForm(FleetManager fleet, int smokeUiMs = 0)
        {
            _fleet = fleet;
            Text = BrandSig.WindowTitle;
            Size = new Size(1280, 760);
            MinimumSize = new Size(1024, 620);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Theme.BgCanvas;
            ForeColor = Theme.TextPrimary;
            Font = Theme.FontUi;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            _header = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Theme.BgSurface, Padding = new Padding(12, 8, 12, 8) };
            var lblBrand = new Label
            {
                Text = "MOD X · H TEAM  —  AUTO UP SKH v" + BrandSig.AppVersion,
                Font = Theme.FontTitle, ForeColor = Theme.AccentAmber, AutoSize = true, Location = new Point(12, 7)
            };
            var lblSub = new Label
            {
                Text = "Native C# WinForms + Pure Rust IOCP Swarm (Win Server 2012 R2 – Win 11 · Siêu nhẹ RAM)",
                Font = Theme.FontSmall, ForeColor = Theme.TextMuted, AutoSize = true, Location = new Point(12, 29)
            };
            _lblKpiMain = new Label
            {
                Text = "Đang chạy: 0/5 · SKH: 0 · Sao: 0 · Bộ 5/5: 0",
                UseMnemonic = false, Font = Theme.FontBold, ForeColor = Theme.TextPrimary, AutoSize = true, Location = new Point(620, 8)
            };
            _lblKpiRam = new Label
            {
                Text = "QLTK: 0 MB · Swarm: 0 MB · Socket: 127.0.0.1:" + _fleet.Hub.Port,
                UseMnemonic = false, Font = Theme.FontSmall, ForeColor = Theme.AccentGreen, AutoSize = true, Location = new Point(620, 29)
            };
            _btnUpdate = Theme.MakeBtn("⬆ Cập nhật", Theme.BgCard, 114, 28);
            _btnUpdate.Location = new Point(1130, 12);
            _btnUpdate.Click += (s, e) => HandleUpdateClick();
            _header.Controls.AddRange(new Control[] { lblBrand, lblSub, _lblKpiMain, _lblKpiRam, _btnUpdate });
            _header.Resize += (s, e) => LayoutHeaderKpi();

            _maintBar = new Panel
            {
                Dock = DockStyle.Top, Height = 30, Visible = false, BackColor = Color.FromArgb(120, 53, 15),
                Padding = new Padding(10, 2, 10, 2)
            };
            _lblMaint = new Label
            {
                Dock = DockStyle.Fill, BackColor = Color.Transparent,
                ForeColor = Color.FromArgb(254, 243, 199), Font = Theme.FontBold, TextAlign = ContentAlignment.MiddleLeft
            };
            _btnResumeMaint = Theme.MakeBtn("▶ Vào lại ngay", Theme.AccentGreen, 118, 24);
            _btnResumeMaint.Dock = DockStyle.Right;
            _btnResumeMaint.Click += (s, e) => { _fleet.ForceResumeMaintenanceNow(); RefreshActiveTab(); };
            _maintBar.Controls.Add(_lblMaint);
            _maintBar.Controls.Add(_btnResumeMaint);

            _tabs = new DarkTabControl { Dock = DockStyle.Fill };
            _accountsTab = new AccountsTab(_fleet);
            _profilesTab = new ProfilesTab(_fleet);
            _lootTab = new LootTab(_fleet);
            _proxyTab = new ProxyTab(_fleet);
            _settingsTab = new SettingsTab(_fleet);
            _logsTab = new LogsTab(_fleet);

            AddTab("Tài khoản (Ctrl+1)", _accountsTab);
            AddTab("Cấu hình Farm (Ctrl+2)", _profilesTab);
            AddTab("Kho SKH & Set (Ctrl+3)", _lootTab);
            AddTab("Kho Proxy (Ctrl+4)", _proxyTab);
            AddTab("Cài đặt VPS (Ctrl+5)", _settingsTab);
            AddTab("Nhật ký (Ctrl+6)", _logsTab);
            _tabs.SelectedIndexChanged += (s, e) => RefreshActiveTab();

            Controls.Add(_tabs);
            Controls.Add(_maintBar);
            Controls.Add(_header);

            _tray = new NotifyIcon { Text = "MOD X · Auto Up SKH", Visible = true };
            try { _tray.Icon = Icon ?? SystemIcons.Application; } catch { _tray.Icon = SystemIcons.Application; }
            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("Mở cửa sổ QLTK", null, (s, e) => RestoreWindow());
            trayMenu.Items.Add("Dừng tất cả acc", null, (s, e) => _fleet.StopAll());
            trayMenu.Items.Add("Thoát hoàn toàn", null, (s, e) => { _forceExit = true; Close(); });
            _tray.ContextMenuStrip = trayMenu;
            _tray.DoubleClick += (s, e) => RestoreWindow();

            _refreshTimer = new System.Windows.Forms.Timer { Interval = 600 };
            int tickCounter = 0;
            _refreshTimer.Tick += (s, e) =>
            {
                RefreshActiveTab();
                tickCounter++;
                if (tickCounter == 5 || tickCounter % 200 == 0)
                    Win32Native.TrimProcessMemory(System.Diagnostics.Process.GetCurrentProcess().Id);
            };
            _refreshTimer.Start();

            if (smokeUiMs > 0)
            {
                var closeTimer = new System.Windows.Forms.Timer { Interval = Math.Max(200, smokeUiMs) };
                closeTimer.Tick += (s, e) => { closeTimer.Stop(); _forceExit = true; Close(); };
                closeTimer.Start();
            }

            Shown += (s, e) =>
            {
                RefreshActiveTab();
                LayoutHeaderKpi();
                if (smokeUiMs <= 0) CheckUpdateInBackground();
            };
        }

        private void LayoutHeaderKpi()
        {
            if (_header == null) return;
            _btnUpdate.Left = Math.Max(440, _header.ClientSize.Width - _btnUpdate.Width - 12);
            int rightEdge = _btnUpdate.Left - 14;
            _lblKpiMain.Left = Math.Max(410, rightEdge - _lblKpiMain.Width);
            _lblKpiRam.Left = Math.Max(410, rightEdge - _lblKpiRam.Width);
        }

        private void CheckUpdateInBackground()
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var res = UpdaterClient.CheckLatest(6000);
                if (res.Ok && res.HasUpdate && !IsDisposed)
                {
                    _latestUpdate = res;
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            _btnUpdate.Text = "⬆ " + res.LatestVersion;
                            _btnUpdate.BackColor = Theme.AccentAmber;
                            _btnUpdate.ForeColor = Color.Black;
                            LayoutHeaderKpi();
                        }));
                    }
                    catch { }
                }
            });
        }

        private void HandleUpdateClick()
        {
            _btnUpdate.Enabled = false;
            string prevText = _btnUpdate.Text;
            _btnUpdate.Text = "Đang kiểm...";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var res = _latestUpdate != null && _latestUpdate.Ok ? _latestUpdate : UpdaterClient.CheckLatest(9000);
                if (!IsDisposed) BeginInvoke((Action)(() =>
                {
                    _btnUpdate.Enabled = true;
                    _btnUpdate.Text = prevText;
                    if (!res.Ok)
                    {
                        MessageBox.Show(this, "Không kiểm tra được bản cập nhật:\n" + res.Error, "Cập nhật", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return;
                    }
                    _latestUpdate = res;
                    if (!res.HasUpdate)
                    {
                        var ans = MessageBox.Show(this,
                            string.Format("Đang ở bản mới nhất v{0} (trên máy chủ: {1}).\n\nBạn vẫn muốn chạy update.exe để cài lại tệp sạch (giữ nguyên 100% data/)?",
                                BrandSig.AppVersion, res.LatestVersion),
                            "Cập nhật MOD X Auto Up SKH", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                        if (ans != DialogResult.Yes) return;
                    }
                    else
                    {
                        var ans = MessageBox.Show(this,
                            string.Format("Đã có bản mới {0} (hiện tại v{1}).\n\nCập nhật ngay? Công cụ sẽ tự đóng, giữ nguyên 100% data/ và mở lại!",
                                res.LatestVersion, BrandSig.AppVersion),
                            "Có bản cập nhật mới", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                        if (ans != DialogResult.Yes) return;
                    }
                    string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                    string err;
                    _fleet.StopAll("Đóng phiên để cập nhật");
                    if (!UpdaterClient.LaunchUpdater(baseDir, Process.GetCurrentProcess().Id, res.DownloadUrl, res.LatestVersion, out err))
                    {
                        MessageBox.Show(this, "Không khởi chạy được update.exe:\n" + err, "Lỗi cập nhật", MessageBoxButtons.OK, MessageBoxIcon.Error);
                        return;
                    }
                    _forceExit = true;
                    Close();
                }));
            });
        }

        private void AddTab(string title, Control content)
        {
            var tp = new TabPage(title) { BackColor = Theme.BgCanvas, Padding = new Padding(0) };
            tp.Controls.Add(content);
            _tabs.TabPages.Add(tp);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData >= (Keys.Control | Keys.D1) && keyData <= (Keys.Control | Keys.D6))
            {
                int idx = (int)(keyData & Keys.KeyCode) - (int)Keys.D1;
                if (idx >= 0 && idx < _tabs.TabCount)
                {
                    _tabs.SelectedIndex = idx;
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void RefreshActiveTab()
        {
            try
            {
                var rows = _fleet.GetRows();
                var sum = _fleet.GetSummary(rows);
                _lblKpiMain.Text = string.Format("Chạy: {0}/{1} · Acc: {2} (Xong {3}) · SKH: {4} · Sao: {5} · Bộ 5/5: {6} · Proxy: {7}/{8}",
                    sum.RunningTabs, sum.MaxTabs, sum.TotalAccounts, sum.DoneAccounts, sum.TotalSKH, sum.TotalStars, sum.CompleteSets, sum.LiveProxies, sum.TotalProxies);
                _lblKpiRam.Text = string.Format("QLTK C#: {0} MB · Swarm ({1} acc): {2:0.0} MB · Hub 127.0.0.1:{3} · VN {4}",
                    sum.QltkRamMB, sum.SwarmActive, sum.SwarmRamMB, _fleet.Hub.Port, TimeUtil.NowVietnam().ToString("HH:mm:ss"));
                LayoutHeaderKpi();

                bool showBanner = sum.HasMaintBanner || sum.InMaintenance || sum.OutsideSchedule;
                _maintBar.Visible = showBanner;
                if (showBanner)
                {
                    _lblMaint.Text = "⏸ " + sum.MaintReason;
                    _btnResumeMaint.Visible = sum.InMaintenance || sum.HasMaintBanner;
                }

                int idx = _tabs.SelectedIndex;
                if (idx == 0) _accountsTab.RefreshData(rows);
                else if (idx == 2) _lootTab.RefreshData(rows);
                else if (idx == 5) _logsTab.RefreshData();
            }
            catch { }
        }

        private void RestoreWindow()
        {
            Show();
            WindowState = FormWindowState.Normal;
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_forceExit && e.CloseReason == CloseReason.UserClosing && _fleet.GetSummary().RunningTabs > 0)
            {
                var ans = MessageBox.Show(this,
                    "Đang có tài khoản đang chạy!\n\n- Yes: Thoát hoàn toàn và đóng toàn bộ acc\n- No: Thu gọn xuống khay hệ thống (Tray)\n- Cancel: Giữ nguyên",
                    "Xác nhận đóng QLTK", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (ans == DialogResult.Cancel) { e.Cancel = true; return; }
                if (ans == DialogResult.No) { e.Cancel = true; Hide(); return; }
            }
            _refreshTimer.Stop();
            _tray.Visible = false;
            _tray.Dispose();
            base.OnFormClosing(e);
        }
    }
}
