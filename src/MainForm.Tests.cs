// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace IsItCooked
{
    public partial class MainForm
    {
        TextBox cpuLog, memLog, diskLog;
        DataGridView coreTestGrid, driveGrid;
        RadioButton rbAll, rbCycle;
        NumericUpDown cpuMinutes, cpuSecPerCore, memSize, memMinutes;
        Button cpuStart, cpuStop, memStart, memStop, diskStart, diskStop;
        ProgressBar memBar, diskBar;
        ComboBox diskPick, diskSize;
        Tile cpuT1, cpuT2, cpuT3, memT1, memT2, memT3, diskT1, diskT2, diskT3;
        CpuTest cpuTest; MemTest memTest; DiskTest diskTest;
        System.Windows.Forms.Timer uiTimer;

        FlowLayoutPanel TileRow(out Tile a, string la, out Tile b, string lb, out Tile c, string lc)
        {
            var f = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(108), BackColor = Theme.Bg, WrapContents = false };
            a = new Tile { Label = la, Size = new Size(S(240), S(94)), Margin = new Padding(0, 0, S(12), 0) };
            b = new Tile { Label = lb, Size = new Size(S(240), S(94)), Margin = new Padding(0, 0, S(12), 0) };
            c = new Tile { Label = lc, Size = new Size(S(240), S(94)), Margin = new Padding(0, 0, S(12), 0) };
            f.Controls.Add(a); f.Controls.Add(b); f.Controls.Add(c);
            return f;
        }

        Label Lbl(FlowLayoutPanel bar, string text)
        {
            var l = new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, Margin = new Padding(S(4), S(8), S(2), 0) };
            bar.Controls.Add(l); return l;
        }

        NumericUpDown Num(FlowLayoutPanel bar, int min, int max, int val, int width)
        {
            var n = new NumericUpDown { Minimum = min, Maximum = max, Value = Math.Max(min, Math.Min(max, val)), Width = S(width), BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(S(2), S(5), S(12), 0) };
            bar.Controls.Add(n); return n;
        }

        Button Big(FlowLayoutPanel bar, string text, Color color, EventHandler click)
        {
            var b = Theme.Button(text, true);
            b.BackColor = color; b.Font = new Font("Segoe UI Semibold", 11f); b.Padding = new Padding(S(18), S(4), S(18), S(4)); b.Margin = new Padding(0, 0, S(10), 0);
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(color, 0.2f);
            b.Click += click; bar.Controls.Add(b); return b;
        }

        // ---------- CPU ----------
        void BuildCpuTest()
        {
            var p = Page("CPU test", "CPU stability test", "Every calculation has a known right answer - one wrong answer means the CPU (or its overclock/undervolt) is unstable. Save your work first: an unstable PC may crash.");
            var opts = Toolbar();
            rbAll = new RadioButton { Text = "All cores - maximum heat and load", Checked = true, AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, S(6), S(16), 0) };
            rbCycle = new RadioButton { Text = "One core at a time - best for finding a weak core (Curve Optimizer / PBO)", AutoSize = true, ForeColor = Theme.Text, Margin = new Padding(0, S(6), S(16), 0) };
            opts.Controls.Add(rbAll); opts.Controls.Add(rbCycle);
            var bar = Toolbar();
            Lbl(bar, "Run for (minutes)"); cpuMinutes = Num(bar, 1, 1440, 30, 70);
            Lbl(bar, "Seconds per core"); cpuSecPerCore = Num(bar, 5, 3600, 60, 70);
            cpuStart = Big(bar, "▶  Start", Theme.Good, (s, e) => StartCpu());
            cpuStop = Big(bar, "■  Stop", Theme.Bad, (s, e) => { if (cpuTest != null) cpuTest.Stop = true; });
            var tiles = TileRow(out cpuT1, "Result", out cpuT2, "Elapsed", out cpuT3, "Calculations checked");
            coreTestGrid = Grid("Core", 15, "Logical CPUs", 20, "Errors", 15, "Highest clock seen", 25);
            coreTestGrid.Dock = DockStyle.Top; coreTestGrid.Height = S(30) + S(26) * Math.Max(1, Native.PhysicalCores().Count) + 2; coreTestGrid.ScrollBars = ScrollBars.None;
            cpuLog = LogBox(); cpuLog.Dock = DockStyle.Fill;
            Arrange(p, opts, bar, tiles, coreTestGrid, new Panel { Dock = DockStyle.Top, Height = S(10), BackColor = Theme.Bg }, cpuLog);
        }

        void StartCpu()
        {
            if (cpuTest != null && cpuTest.Running) return;
            cpuTest = new CpuTest { CycleCores = rbCycle.Checked, DurationSeconds = (int)cpuMinutes.Value * 60, SecondsPerCore = (int)cpuSecPerCore.Value, Log = s => Log(cpuLog, DateTime.Now.ToString("HH:mm:ss") + "  " + s) };
            coreTestGrid.Rows.Clear();
            new Thread(cpuTest.Run) { IsBackground = true }.Start();
        }

        // ---------- Memory ----------
        void BuildMemTest()
        {
            var p = Page("Memory test", "Memory (RAM) stability test", "Fills free RAM with test patterns from every CPU thread and checks every bit. Close games and browsers first so more RAM gets tested. Any error = memory settings (EXPO/XMP, timings) are unstable.");
            var bar = Toolbar();
            Lbl(bar, "Amount of RAM (MB)");
            long total = (long)(Native.Memory().ullTotalPhys >> 20);
            memSize = Num(bar, 256, (int)total, (int)MemTest.SuggestedMB(), 100);
            Btn(bar, "Use all free RAM", false, (s, e) => memSize.Value = Math.Min(memSize.Maximum, MemTest.SuggestedMB()));
            Lbl(bar, "Run for (minutes)"); memMinutes = Num(bar, 1, 1440, 30, 70);
            memStart = Big(bar, "▶  Start", Theme.Good, (s, e) => StartMem());
            memStop = Big(bar, "■  Stop", Theme.Bad, (s, e) => { if (memTest != null) memTest.Stop = true; });
            var tiles = TileRow(out memT1, "Result", out memT2, "Elapsed", out memT3, "Passes completed");
            memBar = new ProgressBar { Dock = DockStyle.Top, Height = S(8), Style = ProgressBarStyle.Continuous };
            memLog = LogBox(); memLog.Dock = DockStyle.Fill;
            Arrange(p, bar, tiles, memBar, new Panel { Dock = DockStyle.Top, Height = S(10), BackColor = Theme.Bg }, memLog);
        }

        void StartMem()
        {
            if (memTest != null && memTest.Running) return;
            memTest = new MemTest { SizeMB = (long)memSize.Value, Passes = 0, Log = s => Log(memLog, DateTime.Now.ToString("HH:mm:ss") + "  " + s) };
            new Thread(memTest.Run) { IsBackground = true }.Start();
        }

        // ---------- Drives ----------
        void BuildDiskTest()
        {
            var p = Page("Drive test", "Drives: health & write test", "Health, wear and permissions for each drive, plus a write + read-back test that bypasses Windows' cache. 32-64 GB shows when an SSD's fast cache runs out.");
            driveGrid = Grid("Drive", 6, "Label", 9, "Free / size", 12, "Disk", 26, "Type", 8, "Health", 8, "Temp", 6, "Power-on", 8, "Normal apps can write?", 22);
            driveGrid.Dock = DockStyle.Top; driveGrid.Height = S(150);
            var bar = Toolbar();
            Btn(bar, "Refresh", false, (s, e) => Background("Reading drives", () => { var r = Drives.List(); Ui(() => FillDrives(r)); }, () => { }));
            Lbl(bar, "Test drive");
            diskPick = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(70), FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(S(2), S(5), S(12), 0) };
            bar.Controls.Add(diskPick);
            Lbl(bar, "Size");
            diskSize = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = S(80), FlatStyle = FlatStyle.Flat, BackColor = Theme.Card, ForeColor = Theme.Text, Margin = new Padding(S(2), S(5), S(12), 0) };
            diskSize.Items.AddRange(new object[] { "1 GB", "4 GB", "16 GB", "32 GB", "64 GB" }); diskSize.SelectedIndex = 1;
            bar.Controls.Add(diskSize);
            diskStart = Big(bar, "▶  Start", Theme.Good, (s, e) => StartDisk());
            diskStop = Big(bar, "■  Stop", Theme.Bad, (s, e) => { if (diskTest != null) diskTest.Stop = true; });
            var tiles = TileRow(out diskT1, "Result", out diskT2, "Progress", out diskT3, "Phase");
            diskBar = new ProgressBar { Dock = DockStyle.Top, Height = S(8), Style = ProgressBarStyle.Continuous };
            diskLog = LogBox(); diskLog.Dock = DockStyle.Fill;
            Arrange(p, driveGrid, new Panel { Dock = DockStyle.Top, Height = S(12), BackColor = Theme.Bg }, bar, tiles, diskBar, new Panel { Dock = DockStyle.Top, Height = S(10), BackColor = Theme.Bg }, diskLog);

            uiTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            uiTimer.Tick += (s, e) => UpdateTestStatus();
            uiTimer.Start();
        }

        void FillDrives(List<DriveRow> rows)
        {
            driveGrid.Rows.Clear();
            foreach (var r in rows)
            {
                int i = driveGrid.Rows.Add(r.Letter, r.Label, string.Format("{0:0} / {1:0} GB", r.FreeGB, r.SizeGB), r.Disk, r.Kind, r.Health, r.Temp, r.PowerOnHours, r.UserWrite);
                var row = driveGrid.Rows[i];
                bool full = r.SizeGB > 0 && r.FreeGB / r.SizeGB < 0.10;
                row.Cells[2].Style.ForeColor = full ? Theme.Warn : Theme.Text;
                row.Cells[5].Style.ForeColor = r.Health == "Healthy" ? Theme.Good : Theme.Bad;
                row.Cells[8].Style.ForeColor = r.WriteProblem ? Theme.Bad : Theme.Good;
            }
            string sel = diskPick.SelectedItem as string;
            diskPick.Items.Clear();
            foreach (var r in rows) diskPick.Items.Add(r.Letter);
            if (diskPick.Items.Count > 0) diskPick.SelectedItem = sel != null && diskPick.Items.Contains(sel) ? sel : diskPick.Items[0];
        }

        void StartDisk()
        {
            if ((diskTest != null && diskTest.Running) || diskPick.SelectedItem == null) return;
            long mb = new[] { 1024L, 4096, 16384, 32768, 65536 }[diskSize.SelectedIndex];
            diskTest = new DiskTest { Root = diskPick.SelectedItem + "\\", SizeMB = mb, Log = s => Log(diskLog, DateTime.Now.ToString("HH:mm:ss") + "  " + s) };
            new Thread(diskTest.Run) { IsBackground = true }.Start();
        }

        // ---------- shared status ----------
        void Result(Tile t, bool hasRun, bool running, long errors)
        {
            if (!hasRun) t.Set("Not run", "press Start", Theme.Muted);
            else if (running) t.Set(errors == 0 ? "Running..." : "ERRORS", errors == 0 ? "no errors so far" : errors + " error(s) - unstable", errors == 0 ? Theme.Accent : Theme.Bad);
            else t.Set(errors == 0 ? "PASS" : "FAIL", errors == 0 ? "no errors found" : errors + " error(s) - see log", errors == 0 ? Theme.Good : Theme.Bad);
        }

        void UpdateTestStatus()
        {
            var c = cpuTest; bool cr = c != null && c.Running;
            cpuStart.Enabled = !cr; cpuStop.Enabled = cr;
            Result(cpuT1, c != null, cr, c == null ? 0 : c.Errors);
            cpuT2.Set(c == null ? "-" : (DateTime.Now - c.Started).ToString(@"hh\:mm\:ss"), c == null ? "" : c.Phase, Theme.Text);
            cpuT3.Set(c == null ? "-" : c.Iterations.ToString("N0"), "verified work units", Theme.Text);
            if (c != null && c.Cores != null && c.CoreErrors != null && c.CoreMaxMHz != null)
            {
                if (coreTestGrid.Rows.Count != c.Cores.Count)
                {
                    coreTestGrid.Rows.Clear();
                    for (int i = 0; i < c.Cores.Count; i++) coreTestGrid.Rows.Add("Core " + i, string.Join(", ", c.Cores[i].Select(x => x.ToString()).ToArray()), "0", "");
                }
                for (int i = 0; i < c.Cores.Count; i++)
                {
                    var row = coreTestGrid.Rows[i];
                    Set(row.Cells[2], c.CoreErrors[i].ToString());
                    Set(row.Cells[3], c.CoreMaxMHz[i] > 0 ? c.CoreMaxMHz[i].ToString("N0") + " MHz" : "");
                    row.Cells[2].Style.ForeColor = c.CoreErrors[i] > 0 ? Theme.Bad : Theme.Good;
                }
            }
            var m = memTest; bool mr = m != null && m.Running;
            memStart.Enabled = !mr; memStop.Enabled = mr;
            if (mr && (DateTime.Now - m.Started).TotalMinutes >= (double)memMinutes.Value) m.Stop = true;
            Result(memT1, m != null, mr, m == null ? 0 : m.Errors);
            memT2.Set(m == null ? "-" : (DateTime.Now - m.Started).ToString(@"hh\:mm\:ss"), m == null ? "" : m.Phase, Theme.Text);
            memT3.Set(m == null ? "-" : Math.Max(0, m.Pass - (mr ? 1 : 0)).ToString(), m == null ? "" : m.GBps > 0 ? m.GBps.ToString("0.0") + " GB/s" : "", Theme.Text);
            if (m != null) memBar.Value = m.BlocksTotal > 0 ? (int)Math.Min(100, m.BlocksDone * 100 / m.BlocksTotal) : 0;
            var d = diskTest; bool dr = d != null && d.Running;
            diskStart.Enabled = !dr; diskStop.Enabled = dr;
            Result(diskT1, d != null, dr, d == null ? 0 : d.Errors);
            diskT2.Set(d == null ? "-" : (d.Progress * 100).ToString("0") + " %", "", Theme.Text);
            diskT3.Set(d == null ? "-" : d.Phase, "", Theme.Text);
            if (d != null) diskBar.Value = (int)Math.Min(100, d.Progress * 100);
        }

        void StopEverything()
        {
            closing = true;
            if (cpuTest != null) cpuTest.Stop = true;
            if (memTest != null) memTest.Stop = true;
            if (diskTest != null) diskTest.Stop = true;
            var w = csv; csv = null; if (w != null) lock (w) w.Dispose();
            if (uiTimer != null) uiTimer.Stop();
        }
    }
}
