using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace ModX.AutoSkh.UI
{
    public static class Theme
    {
        public static readonly Color BgCanvas = Color.FromArgb(11, 18, 32);      // #0B1220
        public static readonly Color BgSurface = Color.FromArgb(17, 27, 46);     // #111B2E
        public static readonly Color BgCard = Color.FromArgb(24, 36, 58);        // #18243A
        public static readonly Color BgInput = Color.FromArgb(15, 23, 42);       // #0F172A
        public static readonly Color BgHover = Color.FromArgb(30, 45, 72);       // #1E2D48
        public static readonly Color BgRowAlt = Color.FromArgb(19, 30, 50);      // #131E32
        public static readonly Color Border = Color.FromArgb(42, 58, 86);        // #2A3A56
        public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);// #F1F5F9
        public static readonly Color TextMuted = Color.FromArgb(148, 163, 184);  // #94A3B8
        public static readonly Color AccentBlue = Color.FromArgb(37, 99, 235);   // #2563EB
        public static readonly Color AccentCyan = Color.FromArgb(6, 182, 212);   // #06B6D4
        public static readonly Color AccentGreen = Color.FromArgb(16, 185, 129); // #10B981
        public static readonly Color AccentAmber = Color.FromArgb(245, 158, 11); // #F59E0B
        public static readonly Color AccentRed = Color.FromArgb(220, 38, 38);    // #DC2626
        public static readonly Color AccentPurple = Color.FromArgb(124, 58, 237);// #7C3AED

        public static readonly Font FontUi = new Font("Segoe UI", 9f, FontStyle.Regular);
        public static readonly Font FontBold = new Font("Segoe UI", 9f, FontStyle.Bold);
        public static readonly Font FontTitle = new Font("Segoe UI", 11f, FontStyle.Bold);
        public static readonly Font FontSmall = new Font("Segoe UI", 8.25f, FontStyle.Regular);
        public static readonly Font FontMono = new Font("Consolas", 8.75f, FontStyle.Regular);

        public static Button MakeBtn(string text, Color bg, int w = 0, int h = 28)
        {
            var b = new Button
            {
                Text = text,
                UseMnemonic = false,
                BackColor = bg,
                ForeColor = TextPrimary,
                FlatStyle = FlatStyle.Flat,
                Font = FontBold,
                Height = h,
                Cursor = Cursors.Hand,
                AutoSize = w <= 0,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(3, 2, 3, 2)
            };
            if (w > 0) b.Width = w;
            b.FlatAppearance.BorderSize = 1;
            b.FlatAppearance.BorderColor = ControlPaint.Light(bg, 0.15f);
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(bg, 0.12f);
            return b;
        }

        public static TextBox MakeTextBox(int w = 160, bool multiline = false)
        {
            return new TextBox
            {
                Width = w,
                Multiline = multiline,
                BackColor = BgInput,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = FontUi,
                Margin = new Padding(3, 3, 3, 3)
            };
        }

        public static ComboBox MakeCombo(int w = 150)
        {
            return new ComboBox
            {
                Width = w,
                DropDownStyle = ComboBoxStyle.DropDownList,
                BackColor = BgInput,
                ForeColor = TextPrimary,
                FlatStyle = FlatStyle.Flat,
                Font = FontUi,
                Margin = new Padding(3, 3, 3, 3)
            };
        }

        public static NumericUpDown MakeNum(decimal min, decimal max, decimal val, int w = 78, int decimals = 0)
        {
            return new NumericUpDown
            {
                Minimum = min,
                Maximum = max,
                Value = Math.Max(min, Math.Min(max, val)),
                DecimalPlaces = decimals,
                Width = w,
                BackColor = BgInput,
                ForeColor = TextPrimary,
                BorderStyle = BorderStyle.FixedSingle,
                Font = FontUi,
                Margin = new Padding(3, 3, 3, 3)
            };
        }

        public static CheckBox MakeCheck(string text)
        {
            return new CheckBox
            {
                Text = text,
                UseMnemonic = false,
                AutoSize = true,
                ForeColor = TextPrimary,
                BackColor = Color.Transparent,
                Font = FontUi,
                Margin = new Padding(4, 4, 8, 4)
            };
        }

        public static Label MakeLabel(string text, bool muted = false, bool bold = false)
        {
            return new Label
            {
                Text = text,
                UseMnemonic = false,
                AutoSize = true,
                ForeColor = muted ? TextMuted : TextPrimary,
                BackColor = Color.Transparent,
                Font = bold ? FontBold : FontUi,
                Margin = new Padding(3, 5, 3, 2)
            };
        }

        public static GroupBox MakeGroup(string title)
        {
            return new GroupBox
            {
                Text = "  " + (title ?? "").Replace("&", "&&") + "  ",
                ForeColor = AccentCyan,
                BackColor = BgSurface,
                Font = FontBold,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(8, 6, 8, 8),
                Margin = new Padding(5)
            };
        }

        public static DataGridView MakeGrid()
        {
            var g = new DataGridView
            {
                Dock = DockStyle.Fill,
                BackgroundColor = BgCanvas,
                GridColor = Border,
                BorderStyle = BorderStyle.None,
                RowHeadersVisible = false,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = true,
                ReadOnly = true,
                EnableHeadersVisualStyles = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Font = FontUi,
                RowTemplate = { Height = 28 },
                ColumnHeadersHeight = 32,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing
            };
            g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = BgCard,
                ForeColor = TextPrimary,
                Font = FontBold,
                Alignment = DataGridViewContentAlignment.MiddleLeft,
                Padding = new Padding(6, 0, 6, 0),
                SelectionBackColor = BgCard,
                SelectionForeColor = TextPrimary
            };
            g.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = BgSurface,
                ForeColor = TextPrimary,
                SelectionBackColor = Color.FromArgb(30, 58, 110),
                SelectionForeColor = Color.White,
                Padding = new Padding(5, 0, 5, 0)
            };
            g.AlternatingRowsDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = BgRowAlt,
                ForeColor = TextPrimary,
                SelectionBackColor = Color.FromArgb(30, 58, 110),
                SelectionForeColor = Color.White,
                Padding = new Padding(5, 0, 5, 0)
            };
            EnableDoubleBuffer(g);
            return g;
        }

        public static void EnableDoubleBuffer(Control ctrl)
        {
            try
            {
                var pi = typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic);
                if (pi != null) pi.SetValue(ctrl, true, null);
            }
            catch { }
        }

        public static Color StateColor(string fsm)
        {
            switch (fsm)
            {
                case "FARM": return AccentGreen;
                case "LOGIN":
                case "TRAVEL":
                case "ZONE": return AccentCyan;
                case "BUFF":
                case "STORE":
                case "SELL":
                case "DROP":
                case "MAINT": return AccentAmber;
                case "DEAD":
                case "ERROR": return AccentRed;
                case "DONE": return AccentPurple;
                default: return TextMuted;
            }
        }
    }

    /// <summary>
    /// Crisp owner-drawn Dark TabControl with zero legacy white borders on Win Server 2012 R2 - Win 11.
    /// </summary>
    public class DarkTabControl : TabControl
    {
        public DarkTabControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SizeMode = TabSizeMode.Fixed;
            ItemSize = new Size(146, 34);
            Font = Theme.FontBold;
        }

        protected override void OnPaintBackground(PaintEventArgs pevent)
        {
            using (var br = new SolidBrush(Theme.BgCanvas))
                pevent.Graphics.FillRectangle(br, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            using (var bg = new SolidBrush(Theme.BgCanvas)) g.FillRectangle(bg, ClientRectangle);

            for (int i = 0; i < TabCount; i++)
            {
                Rectangle r = GetTabRect(i);
                bool sel = (i == SelectedIndex);
                using (var br = new SolidBrush(sel ? Theme.BgCard : Theme.BgSurface))
                    g.FillRectangle(br, r);
                if (sel)
                {
                    using (var accent = new SolidBrush(Theme.AccentBlue))
                        g.FillRectangle(accent, r.Left, r.Bottom - 3, r.Width, 3);
                }
                using (var pen = new Pen(Theme.Border))
                    g.DrawRectangle(pen, r.Left, r.Top, r.Width - 1, r.Height - 1);

                TextRenderer.DrawText(g, TabPages[i].Text, sel ? Theme.FontBold : Theme.FontUi, r,
                    sel ? Theme.TextPrimary : Theme.TextMuted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }

            if (TabCount > 0)
            {
                var dr = DisplayRectangle;
                using (var pen = new Pen(Theme.Border))
                    g.DrawRectangle(pen, dr.Left - 1, dr.Top - 1, dr.Width + 1, dr.Height + 1);
            }
        }
    }
}
