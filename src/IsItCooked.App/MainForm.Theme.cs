// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace IsItCooked
{
    /// <summary>Dark theme colours and small custom-drawn controls (C# 5 / WinForms, no dependencies).</summary>
    public static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(24, 25, 28);
        public static readonly Color Side = Color.FromArgb(18, 19, 21);
        public static readonly Color Panel = Color.FromArgb(34, 36, 40);
        public static readonly Color Card = Color.FromArgb(43, 45, 50);
        public static readonly Color Line = Color.FromArgb(58, 60, 66);
        public static readonly Color Text = Color.FromArgb(232, 233, 236);
        public static readonly Color Muted = Color.FromArgb(150, 154, 162);
        public static readonly Color Accent = Color.FromArgb(76, 141, 255);
        public static readonly Color Good = Color.FromArgb(59, 179, 103);
        public static readonly Color Warn = Color.FromArgb(240, 178, 50);
        public static readonly Color Bad = Color.FromArgb(237, 66, 69);
        public static readonly Color Info = Color.FromArgb(88, 150, 240);

        public static Color ForLevel(int level) { return level >= 3 ? Bad : level == 2 ? Warn : level == 1 ? Info : Good; }

        /// <summary>Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on Windows 10.</summary>
        static string iconFont;
        public static string IconFont
        {
            get
            {
                if (iconFont == null)
                    using (var f = new Font("Segoe Fluent Icons", 12f)) iconFont = f.Name == "Segoe Fluent Icons" ? f.Name : "Segoe MDL2 Assets";
                return iconFont;
            }
        }

        public static GraphicsPath Round(Rectangle r, int rad)
        {
            var p = new GraphicsPath();
            int d = rad * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        public static void StyleGrid(DataGridView g, float k)
        {
            g.BackgroundColor = Panel; g.GridColor = Line; g.BorderStyle = BorderStyle.None;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersDefaultCellStyle.BackColor = Card;
            g.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
            g.ColumnHeadersDefaultCellStyle.SelectionBackColor = Card;
            g.ColumnHeadersDefaultCellStyle.Font = new Font("Segoe UI Semibold", 9f);
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = (int)(30 * k);
            g.DefaultCellStyle.BackColor = Panel; g.DefaultCellStyle.ForeColor = Text;
            g.DefaultCellStyle.SelectionBackColor = Color.FromArgb(52, 62, 84); g.DefaultCellStyle.SelectionForeColor = Text;
            g.DefaultCellStyle.Font = new Font("Segoe UI", 9.5f);
            g.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(38, 40, 44);
            g.RowHeadersVisible = false; g.AllowUserToAddRows = false; g.AllowUserToDeleteRows = false; g.AllowUserToResizeRows = false;
            g.ReadOnly = true; g.SelectionMode = DataGridViewSelectionMode.FullRowSelect; g.MultiSelect = false;
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.RowTemplate.Height = (int)(26 * k);
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        }

        public static Button Button(string text, bool primary)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, AutoSize = true, Cursor = Cursors.Hand, Font = new Font("Segoe UI Semibold", 9.5f),
                BackColor = primary ? Accent : Card, ForeColor = primary ? Color.White : Text, Padding = new Padding(10, 3, 10, 3), Margin = new Padding(0, 0, 8, 0) };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(100, 160, 255) : Line;
            return b;
        }
    }

    /// <summary>Rounded card with a coloured status strip, a title, a big headline and a plain-English line.</summary>
    public class StatusCard : Control
    {
        public Color StripColor = Theme.Good;
        public string Title = "", Headline = "", Detail = "";
        public StatusCard() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Bg; }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(r, 10)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
            using (var b = new SolidBrush(StripColor)) g.FillRectangle(b, 0, 10, 5, Height - 20);
            float k = DeviceDpi / 96f; int pad = (int)(16 * k);
            using (var f = new Font("Segoe UI", 9f)) TextRenderer.DrawText(g, Title.ToUpperInvariant(), f, new Point(pad, (int)(10 * k)), Theme.Muted, TextFormatFlags.NoPrefix);
            using (var f = new Font("Segoe UI Semibold", 15f)) TextRenderer.DrawText(g, Headline, f, new Point(pad - 2, (int)(28 * k)), StripColor);
            using (var f = new Font("Segoe UI", 9f))
                TextRenderer.DrawText(g, Detail, f, new Rectangle(pad, (int)(62 * k), Width - pad * 2, Height - (int)(66 * k)), Theme.Text, TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
        }
    }

    /// <summary>Big live number tile: label, value, and min/max underneath.</summary>
    public class Tile : Control
    {
        public string Label = "", Value = "-", Sub = "";
        public Color ValueColor = Theme.Text;
        public Tile() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Bg; }

        public void Set(string value, string sub, Color c)
        {
            if (value == Value && sub == Sub && c == ValueColor) return;
            Value = value; Sub = sub; ValueColor = c; Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Theme.Round(new Rectangle(0, 0, Width - 1, Height - 1), 10)) using (var b = new SolidBrush(Theme.Card)) g.FillPath(b, path);
            float k = DeviceDpi / 96f; int pad = (int)(14 * k);
            using (var f = new Font("Segoe UI", 9f)) TextRenderer.DrawText(g, Label, f, new Point(pad, (int)(9 * k)), Theme.Muted);
            using (var f = new Font("Segoe UI Semibold", 19f)) TextRenderer.DrawText(g, Value, f, new Point(pad - 3, (int)(28 * k)), ValueColor);
            using (var f = new Font("Segoe UI", 8.5f)) TextRenderer.DrawText(g, Sub, f, new Point(pad, Height - (int)(24 * k)), Theme.Muted);
        }
    }

    /// <summary>Sidebar navigation button with an icon glyph.</summary>
    public class NavButton : Control
    {
        public string Glyph = "";
        public bool Selected;
        bool hover;
        public NavButton() { SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Side; Cursor = Cursors.Hand; }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Side);
            float k = DeviceDpi / 96f;
            if (Selected || hover)
                using (var path = Theme.Round(new Rectangle((int)(6 * k), 2, Width - (int)(12 * k), Height - 4), 6))
                using (var b = new SolidBrush(Selected ? Color.FromArgb(40, 46, 60) : Color.FromArgb(32, 34, 38))) g.FillPath(b, path);
            if (Selected) using (var b = new SolidBrush(Theme.Accent)) g.FillRectangle(b, (int)(6 * k), (int)(10 * k), (int)(3 * k), Height - (int)(20 * k));
            using (var f = new Font(Theme.IconFont, 12f)) TextRenderer.DrawText(g, Glyph, f, new Rectangle((int)(16 * k), 0, (int)(28 * k), Height), Selected ? Theme.Accent : Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
            using (var f = new Font("Segoe UI", 10f)) TextRenderer.DrawText(g, Text, f, new Rectangle((int)(50 * k), 0, Width, Height), Selected ? Theme.Text : Color.FromArgb(200, 202, 208), TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
    }
}
