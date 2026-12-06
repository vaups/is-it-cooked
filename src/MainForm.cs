// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace IsItCooked
{
    public partial class MainForm : Form
    {
        float k = 1f;
        bool isAdmin;
        Panel sidebar, content;
        readonly List<NavButton> navs = new List<NavButton>();
        readonly Dictionary<string, Panel> pages = new Dictionary<string, Panel>();
        string currentPage = "";
        Label statusLabel;
        Font mono;

        // health / crash state
        string inventoryText = "";
        List<Finding> findings = new List<Finding>();
        List<CrashEvent> events = new List<CrashEvent>();
        List<DumpInfo> dumps = new List<DumpInfo>();
        readonly Dictionary<string, StatusCard> cards = new Dictionary<string, StatusCard>();
        FlowLayoutPanel cardFlow;
        RichTextBox findingsBox;
        DataGridView crashGrid;
        TextBox crashDetail;
        ComboBox daysBox;
        CheckBox appCrashBox;

        public MainForm()
        {
            using (var g = CreateGraphics()) k = g.DpiX / 96f;
            isAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
            Text = "Is It Cooked? - PC health & stability checker";
            Font = new Font("Segoe UI", 9.5f);
            mono = new Font("Consolas", 9.5f);
            BackColor = Theme.Bg; ForeColor = Theme.Text;
            Size = new Size(S(1280), S(860));
            MinimumSize = new Size(S(1000), S(640));
            StartPosition = FormStartPosition.CenterScreen;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            content = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Padding = new Padding(S(24), S(16), S(24), S(12)) };
            sidebar = new Panel { Dock = DockStyle.Left, Width = S(220), BackColor = Theme.Side };
            Controls.Add(content); Controls.Add(sidebar);
            BuildSidebar();

            BuildOverview();
            BuildCrashes();
            BuildHardwarePages();
            BuildCpuTest();
            BuildMemTest();
            BuildDiskTest();
            BuildAbout();

            Shown += (s, e) =>
            {
                int t; // ISITCOOKED_PAGE=<page index> opens a page directly (used for screenshots)
                var order = navs.Select(n => (string)n.Tag).ToList();
                Show(int.TryParse(Environment.GetEnvironmentVariable("ISITCOOKED_PAGE"), out t) && t >= 0 && t < order.Count ? order[t] : "Overview");
                RefreshAll();
                StartSensors();
                if (Updater.AutoCheck)
                {
                    var delay = new System.Windows.Forms.Timer { Interval = 4000 };   // let the first scan get going first
                    delay.Tick += (s2, e2) => { delay.Stop(); delay.Dispose(); CheckForUpdate(false); };
                    delay.Start();
                }
            };
            FormClosing += (s, e) => StopEverything();
        }

        int S(int px) { return (int)(px * k); }

        // ---------------- shell ----------------
        void BuildSidebar()
        {
            var logo = LoadLogo();
            var title = new Panel { Height = S(70), Dock = DockStyle.Top, BackColor = Theme.Side };
            title.Paint += (s, e) =>
            {
                e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                if (logo != null) e.Graphics.DrawImage(logo, S(16), S(16), S(42), S(42));
                using (var f = new Font("Segoe UI Semibold", 13.5f)) TextRenderer.DrawText(e.Graphics, "Is It Cooked?", f, new Point(S(64), S(16)), Theme.Text, TextFormatFlags.NoPrefix);
                using (var f = new Font("Segoe UI", 8.5f)) TextRenderer.DrawText(e.Graphics, "Find out before it is.", f, new Point(S(66), S(40)), Theme.Muted, TextFormatFlags.NoPrefix);
            };
            var sub = new Panel { Height = S(6), Dock = DockStyle.Top, BackColor = Theme.Side };
            var items = new[]
            {
                "HEALTH", "Overview|\uE80F", "Crashes & errors|\uE7BA",
                "HARDWARE", "CPU|\uE950", "GPU|\uE7F4", "Memory|\uE964", "Storage|\uEDA2", "Power|\uE945", "Fans|\uE9CA",
                "STABILITY TESTS", "CPU test|\uE9D9", "Memory test|\uE9F5", "Drive test|\uE8B7", "MORE", "About & support|\uE946"
            };
            var list = new List<Control>();
            foreach (var it in items)
            {
                if (!it.Contains("|"))
                {
                    list.Add(new Label { Text = it, ForeColor = Color.FromArgb(110, 114, 122), Font = new Font("Segoe UI Semibold", 8f), AutoSize = false, Height = S(30), Dock = DockStyle.Top, Padding = new Padding(S(20), S(12), 0, 0) });
                    continue;
                }
                var p = it.Split('|');
                var nb = new NavButton { Text = p[0], Glyph = p[1], Tag = p[0], Height = S(36), Dock = DockStyle.Top };
                nb.Click += (s, e) => Show((string)((Control)s).Tag);
                navs.Add(nb); list.Add(nb);
            }
            list.Insert(0, sub); list.Insert(0, title);
            for (int i = list.Count - 1; i >= 0; i--) sidebar.Controls.Add(list[i]);

            var bottom = new Panel { Dock = DockStyle.Bottom, Height = S(140), BackColor = Theme.Side, Padding = new Padding(S(16), S(6), S(12), S(10)) };
            statusLabel = new Label { Dock = DockStyle.Fill, ForeColor = Theme.Muted, Font = new Font("Segoe UI", 8.5f), Text = "Ready" };
            var admin = new Label { Dock = DockStyle.Top, Height = S(22), ForeColor = isAdmin ? Theme.Good : Theme.Warn, Text = isAdmin ? "\u25CF Administrator mode" : "\u25CF Limited mode (not admin)" };
            bottom.Controls.Add(statusLabel); bottom.Controls.Add(BuildUpdateLink()); bottom.Controls.Add(admin);
            if (!isAdmin)
            {
                var b = Theme.Button("Restart as admin", false); b.Dock = DockStyle.Bottom;
                b.Click += (s, e) => { try { Process.Start(new ProcessStartInfo(Application.ExecutablePath) { Verb = "runas", UseShellExecute = true }); Close(); } catch { } };
                bottom.Controls.Add(b);
            }
            sidebar.Controls.Add(bottom);
        }

        Panel Page(string name, string title, string subtitle)
        {
            var p = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg, Visible = false };
            var head = new Panel { Dock = DockStyle.Top, Height = S(62), BackColor = Theme.Bg };
            head.Controls.Add(new Label { UseMnemonic = false, Text = subtitle, Name = "sub", ForeColor = Theme.Muted, AutoSize = false, Dock = DockStyle.Top, Height = S(24) });
            head.Controls.Add(new Label { UseMnemonic = false, Text = title, Name = "title", Font = new Font("Segoe UI Semibold", 18f), ForeColor = Theme.Text, AutoSize = false, Dock = DockStyle.Top, Height = S(38) });
            p.Tag = head;
            content.Controls.Add(p);
            pages[name] = p;
            return p;
        }

        void SetTitle(string page, string text)
        {
            Panel p;
            if (!pages.TryGetValue(page, out p)) return;
            var l = p.Controls.Find("title", true).FirstOrDefault();
            if (l != null && l.Text != text) l.Text = text;
        }

        /// <summary>The logo PNG is embedded as resource "logo.png" (copied so the stream can close).</summary>
        static Image LoadLogo()
        {
            try
            {
                using (var s = typeof(MainForm).Assembly.GetManifestResourceStream("logo.png"))
                    if (s != null) using (var img = Image.FromStream(s)) return new Bitmap(img);
            }
            catch { }
            return null;
        }

        static string Verdict(int level) { return level >= 3 ? "Cooked" : level == 2 ? "Getting toasty" : "Not cooked"; }

        void SetSubtitle(string page, string text)
        {
            Panel p;
            if (!pages.TryGetValue(page, out p)) return;
            var l = p.Controls.Find("sub", true).FirstOrDefault();
            if (l != null && l.Text != text) l.Text = text;
        }

        void Show(string name)
        {
            foreach (var kv in pages) kv.Value.Visible = kv.Key == name;
            foreach (var n in navs) { n.Selected = (string)n.Tag == name; n.Invalidate(); }
            currentPage = name;
            sensorsWanted = hwPages.ContainsKey(name) || name == "Overview";
        }

        /// <summary>Docks a page's controls top-to-bottom (header first, the Fill control last).</summary>
        void Arrange(Panel p, params Control[] topToBottom)
        {
            var all = new List<Control> { (Control)p.Tag }; all.AddRange(topToBottom);
            for (int i = all.Count - 1; i >= 0; i--) p.Controls.Add(all[i]);
        }

        FlowLayoutPanel Toolbar()
        {
            return new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, BackColor = Theme.Bg, Padding = new Padding(0, 0, 0, S(10)) };
        }

        Button Btn(FlowLayoutPanel bar, string text, bool primary, EventHandler click)
        {
            var b = Theme.Button(text, primary); b.Click += click; bar.Controls.Add(b); return b;
        }

        Label Note(string text, int height)
        {
            return new Label { UseMnemonic = false, Text = text, Dock = DockStyle.Top, Height = S(height), ForeColor = Theme.Muted, Padding = new Padding(0, 0, 0, S(6)) };
        }

        TextBox LogBox()
        {
            return new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, Font = mono, BackColor = Theme.Panel, ForeColor = Theme.Text, BorderStyle = BorderStyle.None };
        }

        DataGridView Grid(params object[] cols)
        {
            var g = new DataGridView { Dock = DockStyle.Fill };
            Theme.StyleGrid(g, k);
            for (int i = 0; i < cols.Length; i += 2)
            {
                var c = new DataGridViewTextBoxColumn { HeaderText = (string)cols[i], FillWeight = (int)cols[i + 1], SortMode = DataGridViewColumnSortMode.NotSortable };
                g.Columns.Add(c);
            }
            return g;
        }

        void Log(TextBox tb, string line)
        {
            if (tb.IsDisposed) return;
            Action a = () => tb.AppendText(line + Environment.NewLine);
            if (tb.InvokeRequired) tb.BeginInvoke(a); else a();
        }

        void Ui(Action a) { if (IsDisposed || !IsHandleCreated) return; if (InvokeRequired) BeginInvoke(a); else a(); }

        void Background(string what, Action work, Action done)
        {
            statusLabel.Text = what + "...";
            var t = new Thread(() =>
            {
                try { work(); }
                catch (Exception ex) { Ui(() => statusLabel.Text = what + " failed: " + ex.Message); }
                Ui(() => { statusLabel.Text = "Ready"; done(); });
            });
            t.IsBackground = true; t.Start();
        }

        // ---------------- Overview ----------------
        void BuildOverview()
        {
            var p = Page("Overview", "Is it cooked? Checking...", "Not cooked = fine, getting toasty = worth a look, cooked = needs attention. Click Rescan after changing anything.");
            findingsBox = new RichTextBox { Dock = DockStyle.Fill, ReadOnly = true, BorderStyle = BorderStyle.None, BackColor = Theme.Panel, ForeColor = Theme.Text, Font = new Font("Segoe UI", 10f), DetectUrls = false };
            cardFlow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(300), BackColor = Theme.Bg, Padding = new Padding(0, 0, 0, S(6)) };
            foreach (var name in new[] { "Stability", "Graphics", "Hardware errors", "Drives", "Temperatures", "Windows setup" })
            {
                var c = new StatusCard { Title = name, Headline = "Checking...", Detail = "", StripColor = Theme.Muted, Margin = new Padding(0, 0, S(12), S(12)) };
                cards[name] = c; cardFlow.Controls.Add(c);
            }
            cardFlow.Resize += (s, e) => LayoutCards();
            var bar = Toolbar();
            Btn(bar, "Rescan", true, (s, e) => RefreshAll());
            Btn(bar, "Save full report...", false, (s, e) => SaveReport());
            Arrange(p, BuildUpdateBanner(), bar, cardFlow, findingsBox);
        }

        void LayoutCards()
        {
            int cols = cardFlow.ClientSize.Width > S(900) ? 3 : 2;
            int w = (cardFlow.ClientSize.Width - S(12) * cols) / cols;
            foreach (Control c in cardFlow.Controls) c.Size = new Size(Math.Max(S(200), w), S(130));
            cardFlow.Height = (cardFlow.Controls.Count + cols - 1) / cols * S(142) + S(6);
        }

        void SetCard(string name, int level, string headline, string detail)
        {
            StatusCard c;
            if (!cards.TryGetValue(name, out c)) return;
            if (c.Headline == headline && c.Detail == detail && c.StripColor == Theme.ForLevel(level)) return;
            c.StripColor = level < 0 ? Theme.Muted : Theme.ForLevel(level); c.Headline = headline; c.Detail = detail; c.Invalidate();
        }

        void RefreshAll()
        {
            int days = DaysSelected();
            Background("Scanning logs, crash dumps and drives", () =>
            {
                inventoryText = SystemInfo.Inventory();
                events = EventScanner.Scan(Math.Max(days, 365));
                dumps = new List<DumpInfo>();
                try { foreach (var f in Directory.GetFiles(@"C:\Windows\Minidump", "*.dmp")) dumps.Add(DumpAnalyzer.Analyze(f)); }
                catch { if (!isAdmin) inventoryText += "Crash dumps: need administrator mode to read." + Environment.NewLine; }
                var drives = Drives.List();
                findings = SystemInfo.Findings(events, drives, dumps);
                Ui(() => FillDrives(drives));
            }, () =>
            {
                UpdateCards();
                RenderFindings();
                FillCrashes();
                int worst = findings.Where(x => x.Area != "Windows" && x.Area != "Firmware" && x.Area != "Software").Select(x => x.Level).DefaultIfEmpty(0).Max();
                SetTitle("Overview", worst >= 3 ? "Verdict: cooked (but fixable)" : worst == 2 ? "Verdict: getting toasty" : "Verdict: not cooked");
                statusLabel.Text = string.Format("Scan finished {0:HH:mm}. {1} problem(s), {2} warning(s).", DateTime.Now, findings.Count(x => x.Level == 3), findings.Count(x => x.Level == 2));
            });
        }

        void UpdateCards()
        {
            Func<string[], Finding> worst = areas => findings.Where(f => areas.Contains(f.Area)).OrderByDescending(f => f.Level).FirstOrDefault();
            var st = worst(new[] { "Crashes" });
            SetCard("Stability", st == null ? 0 : st.Level, Verdict(st == null ? 0 : st.Level), st == null ? "No blue screens or hard resets recorded." : st.Title);
            var gp = worst(new[] { "GPU" });
            SetCard("Graphics", gp == null || gp.Level < 2 ? 0 : gp.Level, Verdict(gp == null || gp.Level < 2 ? 0 : gp.Level), gp == null ? "No GPU hangs or driver errors logged." : gp.Title);
            var hw = worst(new[] { "Hardware" });
            SetCard("Hardware errors", hw == null ? 0 : hw.Level, Verdict(hw == null ? 0 : hw.Level), hw == null ? "" : (hw.Level == 0 ? "The CPU, memory controller and PCIe bus reported no errors." : hw.Title));
            var dr = worst(new[] { "Drives" });
            SetCard("Drives", dr == null ? 0 : dr.Level, Verdict(dr == null ? 0 : dr.Level), dr == null ? "" : (dr.Level == 0 ? "All drives report healthy with no errors." : dr.Title));
            var ws = worst(new[] { "Windows", "Firmware", "Software" });
            SetCard("Windows setup", ws == null ? 0 : Math.Min(ws.Level, 2), Verdict(ws == null ? 0 : Math.Min(ws.Level, 2)), ws == null ? "No risky tweaks, old firmware or tool pile-up found." : ws.Title);
        }

        void RenderFindings()
        {
            var b = findingsBox;
            b.Clear();
            Action<string, Color, Font> add = (t, c, f) => { b.SelectionStart = b.TextLength; b.SelectionColor = c; b.SelectionFont = f; b.AppendText(t); };
            var head = new Font("Segoe UI Semibold", 11f); var bold = new Font("Segoe UI Semibold", 10f); var reg = new Font("Segoe UI", 9.5f);
            add("What we found\n", Theme.Text, head);
            foreach (var f in findings)
            {
                add("  \u25CF  ", Theme.ForLevel(f.Level), bold);
                add(f.Title + "\n", Theme.Text, bold);
                if (!string.IsNullOrEmpty(f.Detail)) add("       " + f.Detail + "\n", Theme.Muted, reg);
            }
            add("\nYour PC\n", Theme.Text, head);
            add(inventoryText.Replace("\r", ""), Theme.Muted, mono);
            b.SelectionStart = 0; b.ScrollToCaret();
        }

        // ---------------- Crashes ----------------
        void BuildCrashes()
        {
            var p = Page("Crashes & errors", "Crashes & errors", "Blue screens, hard resets, GPU driver errors and hardware/disk errors from Windows' logs. Click a row for details.");
            var split = new SplitContainer { Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, BackColor = Theme.Bg, SplitterWidth = S(8) };
            crashGrid = Grid("When", 16, "Type", 12, "Source", 18, "What happened", 54);
            crashGrid.SelectionChanged += (s, e) =>
            {
                if (crashGrid.SelectedRows.Count == 0) return;
                var tag = crashGrid.SelectedRows[0].Tag;
                var d = tag as DumpInfo; var ev = tag as CrashEvent;
                string txt = d != null ? DumpAnalyzer.Format(d) : ev != null ? ev.Summary + "\n\n" + ev.Detail : "";
                crashDetail.Text = txt.Replace("\r", "").Replace("\n", "\r\n");
            };
            crashDetail = LogBox();
            crashDetail.Dock = DockStyle.Fill;
            split.Panel1.Controls.Add(crashGrid); split.Panel2.Controls.Add(crashDetail);
            var bar = Toolbar();
            Arrange(p, bar, split);
            daysBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(110), FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(0, S(3), S(8), 0) };
            daysBox.Items.AddRange(new object[] { "Last 30 days", "Last 90 days", "Last 180 days", "Last 365 days", "Everything" });
            daysBox.SelectedIndex = 3; daysBox.SelectedIndexChanged += (s, e) => FillCrashes();
            bar.Controls.Add(daysBox);
            Btn(bar, "Rescan", false, (s, e) => RefreshAll());
            Btn(bar, "Open a dump file...", false, (s, e) =>
            {
                using (var dlg = new OpenFileDialog { Filter = "Crash dumps (*.dmp)|*.dmp", InitialDirectory = @"C:\Windows\Minidump" })
                    if (dlg.ShowDialog(this) == DialogResult.OK) crashDetail.Text = DumpAnalyzer.Format(DumpAnalyzer.Analyze(dlg.FileName)).Replace("\r", "").Replace("\n", "\r\n");
            });
            appCrashBox = new CheckBox { Text = "Include app crashes", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(S(6), S(6), 0, 0) };
            appCrashBox.CheckedChanged += (s, e) => FillCrashes();
            bar.Controls.Add(appCrashBox);
            p.Resize += (s, e) => { try { split.SplitterDistance = Math.Max(S(120), (int)(split.Height * 0.6)); } catch { } };
        }

        int DaysSelected()
        {
            if (daysBox == null || daysBox.SelectedIndex < 0) return 365;
            return new[] { 30, 90, 180, 365, 100000 }[daysBox.SelectedIndex];
        }

        void FillCrashes()
        {
            DateTime cutoff = DateTime.Now.AddDays(-DaysSelected());
            var rows = new List<Tuple<DateTime, object, string[], int>>();
            foreach (var e in events.Where(x => x.Time >= cutoff && (appCrashBox.Checked || x.Category != "App crash")))
                rows.Add(Tuple.Create(e.Time, (object)e, new[] { e.Time.ToString("yyyy-MM-dd HH:mm"), e.Category, e.Source, e.Summary }, e.Severity == 2 ? 3 : e.Severity == 1 ? 2 : 0));
            foreach (var d in dumps)
            {
                DateTime t = d.CrashTime ?? d.FileTime;
                if (t < cutoff) continue;
                rows.Add(Tuple.Create(t, (object)d, new[] { t.ToString("yyyy-MM-dd HH:mm"), "Crash dump", Path.GetFileName(d.Path),
                    string.Format("0x{0:X} {1}{2}", d.BugCheck, d.BugCheckName, d.FaultLabel != null ? "  -> " + d.FaultLabel : "") }, 3));
            }
            crashGrid.Rows.Clear();
            foreach (var r in rows.OrderByDescending(x => x.Item1))
            {
                int i = crashGrid.Rows.Add(r.Item3);
                crashGrid.Rows[i].Tag = r.Item2;
                crashGrid.Rows[i].Cells[1].Style.ForeColor = Theme.ForLevel(r.Item4);
            }
            if (rows.Count == 0) crashDetail.Text = "Nothing recorded in this period.";
        }

        void SaveReport()
        {
            using (var dlg = new SaveFileDialog { Filter = "Text file (*.txt)|*.txt", FileName = "IsItCooked-report-" + DateTime.Now.ToString("yyyyMMdd-HHmm") + ".txt", InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
            {
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                var sb = new StringBuilder();
                sb.AppendLine("Is It Cooked? report " + DateTime.Now).AppendLine().AppendLine(inventoryText).AppendLine("FINDINGS");
                foreach (var f in findings) sb.AppendLine("[" + f.Icon + "] " + f.Area + ": " + f.Title).AppendLine("    " + f.Detail);
                sb.AppendLine().AppendLine("SENSORS (current / min / max)");
                foreach (var r in lastReadings) sb.AppendLine(string.Format("{0,-8} {1,-30} {2,-34} {3,12} {4,12} {5,12}", r.Category, r.Device, r.Name, r.Fmt(r.Value), r.Fmt(r.Min), r.Fmt(r.Max)));
                sb.AppendLine().AppendLine("CRASH DUMPS");
                foreach (var d in dumps) sb.AppendLine(DumpAnalyzer.Format(d));
                sb.AppendLine("EVENTS (excluding app crashes)");
                foreach (var e in events.Where(x => x.Category != "App crash")) sb.AppendLine(e.Time.ToString("yyyy-MM-dd HH:mm:ss") + "  " + e.Category.PadRight(14) + e.Summary);
                sb.AppendLine().AppendLine("TEST LOGS").AppendLine(cpuLog.Text).AppendLine(memLog.Text).AppendLine(diskLog.Text);
                File.WriteAllText(dlg.FileName, sb.ToString());
                statusLabel.Text = "Report saved to " + dlg.FileName;
            }
        }
    }
}
