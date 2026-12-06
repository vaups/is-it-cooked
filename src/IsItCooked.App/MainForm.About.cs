// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace IsItCooked
{
    public partial class MainForm
    {
        void BuildAbout()
        {
            var p = Page("About & support", "About " + AppInfo.Name, "Free and open source, for anyone who wants to know why their PC misbehaves.");
            var body = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Bg };

            var logo = LoadLogo();
            var head = new Panel { Width = S(720), Height = S(112), BackColor = Theme.Bg, Margin = new Padding(0) };
            head.Paint += (s, e) =>
            {
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                if (logo != null) e.Graphics.DrawImage(logo, 0, S(6), S(96), S(96));
                using (var f = new Font("Segoe UI Semibold", 20f)) TextRenderer.DrawText(e.Graphics, AppInfo.Name, f, new Point(S(112), S(16)), Theme.Text, TextFormatFlags.NoPrefix);
                using (var f = new Font("Segoe UI", 10f)) TextRenderer.DrawText(e.Graphics, "Version " + AppInfo.Version + "  ·  Find out before it is.", f, new Point(S(115), S(58)), Theme.Muted, TextFormatFlags.NoPrefix);
            };
            body.Controls.Add(head);

            var buttons = new FlowLayoutPanel { AutoSize = true, BackColor = Theme.Bg, Margin = new Padding(0, S(4), 0, S(16)) };
            var kofi = Theme.Button("♥  Support on Ko-fi", true);
            kofi.BackColor = Color.FromArgb(255, 94, 91);
            kofi.FlatAppearance.MouseOverBackColor = Color.FromArgb(255, 128, 125);
            kofi.Click += (s, e) => OpenUrl(AppInfo.DonateUrl);
            buttons.Controls.Add(kofi);
            LinkButton(buttons, "View on GitHub", AppInfo.RepoUrl);
            LinkButton(buttons, "Tutorial", AppInfo.RepoUrl + "/blob/main/docs/TUTORIAL.md");
            LinkButton(buttons, "Report a problem", AppInfo.RepoUrl + "/issues/new/choose");
            body.Controls.Add(buttons);
            body.Controls.Add(UpdatesSection());

            body.Controls.Add(Section("Support the project",
                "Is It Cooked? is free and always will be. If it helped you track down a crash or saved you a trip to the repair shop, a coffee on Ko-fi keeps it going. " +
                "Testing it on your hardware and reporting bugs helps just as much."));
            body.Controls.Add(Section("Your privacy",
                "No telemetry, no accounts, no ads: nothing about your PC is sent anywhere. When it starts, the app asks GitHub for the latest version number " +
                "(you can turn that off above). It downloads only when you click: an update, checked against the SHA-256 checksum GitHub publishes for it, " +
                "or the optional PawnIO sensor driver, whose digital signature is checked. Nothing runs unless it passes."));
            body.Controls.Add(Section("License",
                AppInfo.Name + " is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License as published by the " +
                "Free Software Foundation, either version 3 of the License, or (at your option) any later version. It is distributed in the hope that it will be useful, " +
                "but WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. The source code is on GitHub."));
            body.Controls.Add(Section("Built with",
                "LibreHardwareMonitorLib, DiskInfoToolkit, RAMSPDToolkit and BlackSharp (MPL-2.0), HidSharp (Apache-2.0) and Microsoft .NET libraries (MIT). " +
                "Optional sensor driver: PawnIO (GPL-2.0). Details and source links: THIRD-PARTY-NOTICES.md on GitHub."));
            Arrange(p, body);
        }

        Control Section(string title, string text)
        {
            var font = new Font("Segoe UI", 9.5f);
            int width = S(720);
            int h = TextRenderer.MeasureText(text, font, new Size(width, 0), TextFormatFlags.WordBreak).Height + S(6);
            var panel = new Panel { Width = width, Height = S(28) + h, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, S(14)) };
            panel.Controls.Add(new Label { Text = title, Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 0), UseMnemonic = false });
            panel.Controls.Add(new Label { Text = text, Font = font, ForeColor = Theme.Muted, AutoSize = false, Location = new Point(0, S(28)), Size = new Size(width, h), UseMnemonic = false });
            return panel;
        }

        void LinkButton(FlowLayoutPanel bar, string text, string url)
        {
            var b = Theme.Button(text, false);
            b.Click += (s, e) => OpenUrl(url);
            bar.Controls.Add(b);
        }

        /// <summary>Opens a web page in the user's normal browser. Going through Explorer means the browser
        /// doesn't inherit administrator rights when the app itself runs as admin.</summary>
        internal static void OpenUrl(string url)
        {
            try { Process.Start("explorer.exe", "\"" + url + "\""); }
            catch { try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { } }
        }
    }
}
