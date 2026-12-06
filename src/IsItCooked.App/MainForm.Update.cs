// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace IsItCooked
{
    /// <summary>In-app updates (see Updater.cs): a banner on the Overview page, a notice in the sidebar and the
    /// Updates section of the About page. Nothing is installed until the user clicks "Update now".</summary>
    public partial class MainForm
    {
        UpdateInfo pendingUpdate;
        bool updating;
        Panel updateBanner;
        Label updateText, updateLink, updateStatus;
        Button updateNow, updateNotes, updateLater, aboutUpdateNow, aboutCheck;

        /// <summary>Banner shown at the top of the Overview page when a newer version is on GitHub.</summary>
        Panel BuildUpdateBanner()
        {
            updateBanner = new Panel { Dock = DockStyle.Top, Height = S(64), BackColor = Theme.Bg, Padding = new Padding(0, 0, 0, S(12)), Visible = false };
            var card = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(S(18), S(9), S(10), S(9)) };
            card.Paint += (s, e) =>
            {
                e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var path = Theme.Round(new Rectangle(0, 0, card.Width - 1, card.Height - 1), 10)) using (var b = new SolidBrush(Theme.Card)) e.Graphics.FillPath(b, path);
                using (var b = new SolidBrush(Theme.Accent)) e.Graphics.FillRectangle(b, 0, S(8), S(5), card.Height - S(16));
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Theme.Card, Padding = new Padding(0, S(2), 0, 0) };
            updateNow = Theme.Button("Update now", true);
            updateNow.Click += (s, e) => InstallUpdate();
            updateNotes = Theme.Button("What's new", false);
            updateNotes.Click += (s, e) => OpenUrl(pendingUpdate != null ? pendingUpdate.PageUrl : AppInfo.RepoUrl + "/releases/latest");
            updateLater = Theme.Button("Not now", false);
            updateLater.Click += (s, e) => updateBanner.Visible = false;
            buttons.Controls.Add(updateNow); buttons.Controls.Add(updateNotes); buttons.Controls.Add(updateLater);
            updateText = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Text, BackColor = Theme.Card, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true, Font = new Font("Segoe UI Semibold", 10f) };
            card.Controls.Add(updateText); card.Controls.Add(buttons);
            updateBanner.Controls.Add(card);
            return updateBanner;
        }

        /// <summary>Sidebar notice, so an update is visible from every page. Clicking it opens the Overview banner.</summary>
        Label BuildUpdateLink()
        {
            updateLink = new Label { Dock = DockStyle.Top, Height = S(22), ForeColor = Theme.Accent, Cursor = Cursors.Hand, Visible = false, UseMnemonic = false };
            updateLink.Click += (s, e) => { Show("Overview"); if (pendingUpdate != null) updateBanner.Visible = true; };
            return updateLink;
        }

        /// <summary>"Updates" section of the About page: version, check button, automatic-check setting.</summary>
        Control UpdatesSection()
        {
            int width = S(720);
            var panel = new Panel { Width = width, Height = S(150), BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, S(14)) };
            panel.Controls.Add(new Label { Text = "Updates", Font = new Font("Segoe UI Semibold", 11f), ForeColor = Theme.Text, AutoSize = true, Location = new Point(0, 0), UseMnemonic = false });
            updateStatus = new Label { Text = "You have version " + Updater.Current + ".", Font = new Font("Segoe UI", 9.5f), ForeColor = Theme.Muted, AutoSize = false, Location = new Point(0, S(28)), Size = new Size(width, S(40)), UseMnemonic = false };
            panel.Controls.Add(updateStatus);
            var bar = new FlowLayoutPanel { Location = new Point(0, S(70)), AutoSize = true, BackColor = Theme.Bg, WrapContents = false };
            aboutCheck = Theme.Button("Check for updates", false);
            aboutCheck.Click += (s, e) => CheckForUpdate(true);
            aboutUpdateNow = Theme.Button("Update now", true);
            aboutUpdateNow.Visible = false;
            aboutUpdateNow.Click += (s, e) => InstallUpdate();
            bar.Controls.Add(aboutUpdateNow); bar.Controls.Add(aboutCheck);
            panel.Controls.Add(bar);
            var auto = new CheckBox { Text = "Check for updates when the app starts", Checked = Updater.AutoCheck, AutoSize = true, ForeColor = Theme.Text, Location = new Point(0, S(114)), UseMnemonic = false };
            auto.CheckedChanged += (s, e) => Updater.AutoCheck = auto.Checked;
            panel.Controls.Add(auto);
            return panel;
        }

        void SetUpdateStatus(string text, Color color)
        {
            if (updateStatus == null) return;
            updateStatus.Text = text; updateStatus.ForeColor = color;
        }

        /// <summary>Asks GitHub in the background. Automatic checks stay quiet unless they find a newer version.</summary>
        void CheckForUpdate(bool manual)
        {
            if (updating) return;
            if (manual) { SetUpdateStatus("Checking GitHub for a newer version...", Theme.Muted); aboutCheck.Enabled = false; }
            var t = new Thread(() =>
            {
                UpdateInfo u = null; string error = null;
                try { u = Updater.Check(); }
                catch (Exception ex) { error = ex.Message; }
                Ui(() =>
                {
                    aboutCheck.Enabled = true;
                    if (error != null) { if (manual) SetUpdateStatus("Couldn't reach GitHub: " + error, Theme.Warn); return; }
                    if (u == null) { if (manual) SetUpdateStatus("You're up to date: version " + Updater.Current + " is the latest.", Theme.Good); return; }
                    ShowUpdate(u, manual);
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        void ShowUpdate(UpdateInfo u, bool manual)
        {
            pendingUpdate = u;
            updateText.Text = "Version " + u.Version + " is out. You have " + Updater.Current + ".";
            updateNow.Enabled = aboutUpdateNow.Enabled = true;
            updateNow.Visible = aboutUpdateNow.Visible = true;
            updateLater.Visible = true;
            updateLink.Text = "● Update available: " + u.Version;
            updateLink.Visible = true;
            SetUpdateStatus("Version " + u.Version + " is available. You have " + Updater.Current + ".", Theme.Accent);
            if (!manual || currentPage == "Overview") updateBanner.Visible = true;
        }

        /// <summary>Downloads and checks the update, then hands over to the new setup (installed) or the new exe (portable) and closes.</summary>
        void InstallUpdate()
        {
            var u = pendingUpdate;
            if (u == null || updating) return;
            if (u.AssetUrl == null || string.IsNullOrEmpty(u.Sha256)) { OpenUrl(u.PageUrl); return; }   // nothing we can verify: let the user download it
            bool testRunning = (cpuTest != null && cpuTest.Running) || (memTest != null && memTest.Running) || (diskTest != null && diskTest.Running);
            if (testRunning && MessageBox.Show(this, "A stability test is running. Updating closes the app and stops it.\n\nUpdate now anyway?", "Is It Cooked? update",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;

            updating = true;
            updateNow.Enabled = aboutUpdateNow.Enabled = aboutCheck.Enabled = false;
            updateLater.Visible = false;
            updateBanner.Visible = true;
            string last = "";
            Action<string> log = s => { last = s; Ui(() => SetUpdateStatus(s, Theme.Muted)); };
            var t = new Thread(() =>
            {
                string file = Updater.Download(u, log, pct => Ui(() => updateText.Text = "Downloading version " + u.Version + "...  " + pct + "%"));
                Ui(() =>
                {
                    if (file != null)
                    {
                        updateText.Text = "Installing version " + u.Version + ". The app will close and reopen...";
                        if (Updater.Apply(file, s => last = s)) { Close(); return; }
                    }
                    updating = false;
                    updateText.Text = last;
                    SetUpdateStatus(last, Theme.Warn);
                    updateNow.Enabled = aboutUpdateNow.Enabled = aboutCheck.Enabled = true;
                    updateNow.Text = aboutUpdateNow.Text = "Try again";
                    updateLater.Visible = true;
                });
            });
            t.IsBackground = true;
            t.Start();
        }
    }
}
