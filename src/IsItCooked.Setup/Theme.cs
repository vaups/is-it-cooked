// SPDX-License-Identifier: GPL-3.0-or-later
using System.Drawing;
using System.Windows.Forms;

namespace IsItCooked
{
    /// <summary>
    /// Setup's colours and buttons (WinForms, no dependencies, so Setup stays one small file). They match the app's dark
    /// theme and its brand colours: accent blue, and green/amber/red for not cooked / getting toasty / cooked.
    /// </summary>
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

        public static Button Button(string text, bool primary)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, AutoSize = true, Cursor = Cursors.Hand, Font = new Font("Segoe UI Semibold", 9.5f),
                BackColor = primary ? Accent : Card, ForeColor = primary ? Color.White : Text, Padding = new Padding(10, 3, 10, 3), Margin = new Padding(0, 0, 8, 0) };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(100, 160, 255) : Line;
            return b;
        }
    }
}
