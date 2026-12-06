// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace IsItCooked
{
    public partial class MainForm
    {
        class HwPage
        {
            public string Category;
            public FlowLayoutPanel Tiles;
            public readonly Dictionary<string, Tile> TileMap = new Dictionary<string, Tile>();
            public DataGridView Grid, CoreGrid;
            public readonly Dictionary<string, DataGridViewRow> Rows = new Dictionary<string, DataGridViewRow>();
            public Label Missing;
            public Button DriverButton, RecordButton;
        }

        readonly Dictionary<string, HwPage> hwPages = new Dictionary<string, HwPage>();
        volatile bool sensorsWanted, closing;
        List<Reading> lastReadings = new List<Reading>();
        HwMonitor hw;
        StreamWriter csv;
        List<string> csvKeys;

        static readonly Dictionary<string, string[]> TileSpec = new Dictionary<string, string[]>
        {
            { "CPU", new[] { "Temperature", "Package power", "Load", "Average clock" } },
            { "GPU", new[] { "Temperature", "Hot spot", "Power", "Load", "VRAM used" } },
            { "Memory", new[] { "RAM used", "RAM free", "RAM load", "Committed (RAM + page file)" } },
            { "Storage", new[] { "Hottest drive", "Lowest life left", "Total written" } },
            { "Power", new[] { "CPU package", "Graphics card", "CPU + GPU", "+12V rail" } },
            { "Fans", new[] { "Fans spinning", "Fastest fan", "GPU fan" } }
        };

        void BuildHardwarePages()
        {
            var subs = new Dictionary<string, string>
            {
                { "CPU", "Temperature, power, clocks and load for every core. Values: current, and the lowest/highest seen since the app started." },
                { "GPU", "Graphics card temperatures (including hot spot and memory), power, clocks, fan and video memory." },
                { "Memory", "How much RAM is in use. Run the Memory test to check that it is stable." },
                { "Storage", "Drive temperatures, remaining life, data written and activity." },
                { "Power", "CPU and GPU power draw, motherboard voltage rails (+12V, +5V, +3.3V, Vcore) and VRM temperatures." },
                { "Fans", "Every fan the PC exposes: speed (RPM) and the % it's being driven at. Pumps and AIO controllers show here too." }
            };
            foreach (var cat in new[] { "CPU", "GPU", "Memory", "Storage", "Power", "Fans" })
            {
                var hp = new HwPage { Category = cat };
                var p = Page(cat, cat == "Power" ? "Power supply & voltages" : cat == "Memory" ? "Memory (RAM)" : cat, subs[cat]);
                hp.Tiles = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(112), BackColor = Theme.Bg, WrapContents = false };
                foreach (var t in TileSpec[cat])
                {
                    var tile = new Tile { Label = t, Size = new Size(S(200), S(96)), Margin = new Padding(0, 0, S(12), S(12)) };
                    hp.TileMap[t] = tile; hp.Tiles.Controls.Add(tile);
                }
                var bar = Toolbar();
                Btn(bar, "Reset min/max", false, (s, e) => { if (hw != null) hw.ResetMinMax(); });
                hp.RecordButton = Btn(bar, "Record to CSV", false, (s, e) => ToggleCsv());
                hp.DriverButton = Btn(bar, "Get full CPU/fan/voltage sensors...", true, (s, e) => InstallDriver());
                hp.DriverButton.Visible = false;
                hp.Missing = Note("", 44); hp.Missing.ForeColor = Theme.Warn;
                hp.Grid = Grid("Type", 12, "Sensor", 30, "Device", 26, "Current", 11, "Min", 10, "Max", 11);
                var controls = new List<Control> { bar, hp.Missing, hp.Tiles };
                if (cat == "CPU")
                {
                    hp.CoreGrid = Grid("Core", 9, "Load (threads)", 16, "Effective clock", 15, "Clock", 12, "Power", 11, "Voltage (VID)", 14, "Temperature", 13);
                    hp.CoreGrid.Dock = DockStyle.Top; hp.CoreGrid.Height = S(30) + S(26) * Math.Max(1, Native.PhysicalCores().Count) + 2;
                    hp.CoreGrid.ScrollBars = ScrollBars.None;
                    var gap = new Panel { Dock = DockStyle.Top, Height = S(12), BackColor = Theme.Bg };
                    controls.Add(hp.CoreGrid); controls.Add(gap);
                }
                controls.Add(hp.Grid);
                Arrange(p, controls.ToArray());
                hwPages[cat] = hp;
            }
        }

        void StartSensors()
        {
            var t = new Thread(() =>
            {
                try { hw = new HwMonitor(); }
                catch (Exception ex) { Ui(() => statusLabel.Text = "Sensors unavailable: " + ex.Message); return; }
                while (!closing)
                {
                    if (sensorsWanted || csv != null)
                    {
                        List<Reading> r;
                        try { r = hw.Update(); } catch (Exception ex) { Ui(() => statusLabel.Text = "Sensor read error: " + ex.Message); Thread.Sleep(2000); continue; }
                        lastReadings = r;
                        Ui(() => ApplyReadings(r));
                        WriteCsv(r);
                    }
                    Thread.Sleep(1000);
                }
                try { hw.Dispose(); } catch { }
            });
            t.IsBackground = true; t.Start();
        }

        static Reading Pick(List<Reading> list, string cat, string type, params string[] names)
        {
            foreach (var n in names)
            {
                var r = list.FirstOrDefault(x => x.Category == cat && (type == null || x.Type == type) && x.Name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0 && x.Value.HasValue && (x.Value.Value > 0 || x.Type == "Load" || x.Type == "Control" || x.Type == "Fan"));
                if (r != null) return r;
            }
            return null;
        }

        static Color TempColor(Reading r, double warn, double bad)
        {
            if (r == null || !r.Value.HasValue) return Theme.Muted;
            return r.Value.Value >= bad ? Theme.Bad : r.Value.Value >= warn ? Theme.Warn : Theme.Good;
        }

        void SetTile(HwPage hp, string tile, Reading r, Color c)
        {
            Tile t;
            if (!hp.TileMap.TryGetValue(tile, out t)) return;
            if (r == null) t.Set("n/a", "not reported on this PC", Theme.Muted);
            else t.Set(r.Fmt(r.Value), "min " + r.Fmt(r.Min) + "   max " + r.Fmt(r.Max), c);
        }

        void SetTileText(HwPage hp, string tile, string value, string sub, Color c)
        {
            Tile t; if (hp.TileMap.TryGetValue(tile, out t)) t.Set(value, sub, c);
        }

        void ApplyReadings(List<Reading> list)
        {
            if (hw == null) return;
            // discrete GPU first (skip the CPU's integrated graphics when a real card exists)
            var gpuDevices = list.Where(r => r.Category == "GPU").Select(r => r.Device).Distinct().ToList();
            string mainGpu = gpuDevices.FirstOrDefault(d => d.Contains("NVIDIA") || d.Contains("RTX") || d.Contains("Radeon RX") || d.Contains("Arc")) ?? gpuDevices.FirstOrDefault();
            var gpu = list.Where(r => r.Category != "GPU" || r.Device == mainGpu).ToList();

            var cpuT = Pick(list, "CPU", "Temperature", "Tctl", "Tdie", "Package", "CPU (Tctl", "Core");
            var cpuP = Pick(list, "CPU", "Power", "Package", "CPU Package");
            var gpuT = Pick(gpu, "GPU", "Temperature", "GPU Core", "Temperature");
            var gpuP = Pick(gpu, "GPU", "Power", "GPU Package", "Power", "GPU power");
            HwPage hp;

            hp = hwPages["CPU"];
            SetTile(hp, "Temperature", cpuT, TempColor(cpuT, 80, 90));
            SetTile(hp, "Package power", cpuP, Theme.Text);
            SetTile(hp, "Load", Pick(list, "CPU", "Load", "CPU Total", "Total load"), Theme.Text);
            SetTile(hp, "Average clock", Pick(list, "CPU", "Clock", "Average Effective", "Average effective clock", "Cores (Average)"), Theme.Text);
            FillCores(hp, list);

            hp = hwPages["GPU"];
            SetTile(hp, "Temperature", gpuT, TempColor(gpuT, 80, 88));
            var hot = Pick(gpu, "GPU", "Temperature", "Hot Spot");
            SetTile(hp, "Hot spot", hot, TempColor(hot, 95, 105));
            SetTile(hp, "Power", gpuP, Theme.Text);
            SetTile(hp, "Load", Pick(gpu, "GPU", "Load", "GPU Core", "GPU load"), Theme.Text);
            SetTile(hp, "VRAM used", Pick(gpu, "GPU", null, "GPU Memory Used", "VRAM used"), Theme.Text);

            hp = hwPages["Memory"];
            SetTile(hp, "RAM used", Pick(list, "Memory", "Data", "Memory Used"), Theme.Text);
            SetTile(hp, "RAM free", Pick(list, "Memory", "Data", "Memory Available"), Theme.Text);
            var ml = list.FirstOrDefault(r => r.Category == "Memory" && r.Device == "Total Memory" && r.Type == "Load");
            SetTile(hp, "RAM load", ml, ml != null && ml.Value > 90 ? Theme.Warn : Theme.Text);
            SetTile(hp, "Committed (RAM + page file)", list.FirstOrDefault(r => r.Category == "Memory" && r.Device == "Virtual Memory" && r.Name == "Memory Used"), Theme.Text);

            hp = hwPages["Storage"];
            var dtemps = list.Where(r => r.Category == "Storage" && r.Type == "Temperature" && r.Name == "Temperature" && r.Value > 0).OrderByDescending(r => r.Value).ToList();
            if (dtemps.Count > 0) SetTileText(hp, "Hottest drive", dtemps[0].Fmt(dtemps[0].Value), dtemps[0].Device, TempColor(dtemps[0], 60, 70)); else SetTile(hp, "Hottest drive", null, Theme.Muted);
            var life = list.Where(r => r.Category == "Storage" && r.Name == "Life" && r.Value.HasValue).OrderBy(r => r.Value).FirstOrDefault();
            if (life != null) SetTileText(hp, "Lowest life left", life.Fmt(life.Value), life.Device, life.Value < 20 ? Theme.Bad : life.Value < 50 ? Theme.Warn : Theme.Good); else SetTile(hp, "Lowest life left", null, Theme.Muted);
            var written = list.Where(r => r.Category == "Storage" && r.Name == "Data Written" && r.Value.HasValue).ToList();
            if (written.Count > 0) { var sum = new Reading { Unit = "bytes", Value = written.Sum(r => r.Value.Value) }; SetTileText(hp, "Total written", sum.Fmt(sum.Value), "all SSDs, lifetime", Theme.Text); }
            else SetTile(hp, "Total written", null, Theme.Muted);

            hp = hwPages["Power"];
            SetTile(hp, "CPU package", cpuP, Theme.Text);
            SetTile(hp, "Graphics card", gpuP, Theme.Text);
            if (cpuP != null || gpuP != null)
                SetTileText(hp, "CPU + GPU", ((cpuP != null ? cpuP.Value.Value : 0) + (gpuP != null ? gpuP.Value.Value : 0)).ToString("0") + " W", cpuP == null ? "GPU only (CPU needs driver)" : "biggest power users", Theme.Text);
            else SetTile(hp, "CPU + GPU", null, Theme.Muted);
            var v12 = list.FirstOrDefault(r => r.Category == "Power" && r.Type == "Voltage" && (r.Name.Contains("12V") || r.Name.Contains("+12")) && r.Value > 0);
            SetTile(hp, "+12V rail", v12, v12 == null ? Theme.Muted : (v12.Value < 11.4 || v12.Value > 12.6 ? Theme.Bad : Theme.Good));

            hp = hwPages["Fans"];
            var fans = list.Where(r => r.Category == "Fans" && r.Type == "Fan").ToList();
            SetTileText(hp, "Fans spinning", fans.Count(f => f.Value > 0) + " of " + fans.Count, fans.Count == 0 ? "no fan sensors reported" : "0 RPM = fan-stop at idle", Theme.Text);
            var fast = fans.OrderByDescending(f => f.Value ?? 0).FirstOrDefault();
            if (fast != null) SetTileText(hp, "Fastest fan", fast.Fmt(fast.Value), fast.Name, Theme.Text); else SetTile(hp, "Fastest fan", null, Theme.Muted);
            var gf = list.FirstOrDefault(r => r.Category == "Fans" && r.Type == "Control" && r.Device == mainGpu);
            SetTile(hp, "GPU fan", gf, Theme.Text);

            foreach (var page in hwPages.Values)
            {
                if (currentPage == page.Category)
                {
                    var rows = list.Where(r => r.Category == page.Category && (page.Category != "GPU" || r.Device == mainGpu)).ToList();
                    if (page.Category == "GPU") rows.AddRange(list.Where(r => r.Category == "GPU" && r.Device != mainGpu));      // dedicated card first, iGPU after
                    if (page.Category == "Power") rows.AddRange(list.Where(r => (r.Category == "CPU" || r.Category == "GPU") && r.Type == "Power"));
                    FillGrid(page, rows);
                }
                bool needDriver = !hw.CpuSensorsOk && (page.Category == "CPU" || page.Category == "Power" || page.Category == "Fans");
                page.DriverButton.Visible = needDriver;
                page.Missing.Text = needDriver ? hw.Missing : "";
                page.Missing.Visible = page.Missing.Text.Length > 0;
                page.RecordButton.Text = csv != null ? "● Recording - stop" : "Record to CSV";
            }

            // live temperature card on the Overview
            var worstDrive = dtemps.FirstOrDefault();
            int lvl = 0; var parts = new List<string>();
            if (cpuT != null) { parts.Add("CPU " + cpuT.Fmt(cpuT.Value)); if (cpuT.Value >= 90) lvl = 3; else if (cpuT.Value >= 80) lvl = Math.Max(lvl, 2); }
            if (gpuT != null) { parts.Add("GPU " + gpuT.Fmt(gpuT.Value)); if (gpuT.Value >= 88) lvl = 3; else if (gpuT.Value >= 80) lvl = Math.Max(lvl, 2); }
            if (hot != null) parts.Add("hot spot " + hot.Fmt(hot.Value));
            if (worstDrive != null) { parts.Add("drive " + worstDrive.Fmt(worstDrive.Value)); if (worstDrive.Value >= 70) lvl = 3; else if (worstDrive.Value >= 60) lvl = Math.Max(lvl, 2); }
            SetCard("Temperatures", lvl, lvl == 0 ? "Not cooked" : lvl == 2 ? "Getting toasty" : "Cooked",
                string.Join(", ", parts.ToArray()) + (cpuT == null ? ". CPU temperature needs the sensor driver (CPU page)." : "."));
        }

        void FillGrid(HwPage hp, List<Reading> rows)
        {
            var order = new[] { "Temperature", "Power", "Voltage", "Current", "Clock", "Load", "Fan", "Control", "Flow", "Data", "Level", "Throughput", "Factor", "Info" };
            rows = rows.Select((r, i) => new { r, d = rows.FindIndex(x => x.Device == r.Device) }).OrderBy(x => x.d).Select(x => x.r).ToList();
            rows = rows.OrderBy(r => rows.FindIndex(x => x.Device == r.Device)).ThenBy(r => { int i = Array.IndexOf(order, r.Type); return i < 0 ? 99 : i; }).ThenBy(r => Regex.Replace(r.Name, @"\d+", m => m.Value.PadLeft(6, '0'))).ToList();
            var keys = rows.Select(r => r.Key).ToList();
            if (!keys.SequenceEqual(hp.Rows.Keys))
            {
                hp.Grid.Rows.Clear(); hp.Rows.Clear();
                foreach (var r in rows)
                {
                    int i = hp.Grid.Rows.Add(r.Type, r.Name, r.Device, "", "", "");
                    hp.Rows[r.Key] = hp.Grid.Rows[i];
                    hp.Grid.Rows[i].Cells[0].Style.ForeColor = Theme.Muted;
                    hp.Grid.Rows[i].Cells[2].Style.ForeColor = Theme.Muted;
                }
            }
            foreach (var r in rows)
            {
                var row = hp.Rows[r.Key];
                Set(row.Cells[3], r.Fmt(r.Value)); Set(row.Cells[4], r.Type == "Info" ? "" : r.Fmt(r.Min)); Set(row.Cells[5], r.Type == "Info" ? "" : r.Fmt(r.Max));
                if (r.Type == "Temperature" && r.Value.HasValue && !r.Name.Contains("Warning") && !r.Name.Contains("Critical")) row.Cells[3].Style.ForeColor = r.Value >= 90 ? Theme.Bad : r.Value >= 80 ? Theme.Warn : Theme.Text;
            }
        }

        static void Set(DataGridViewCell c, string v) { if (!Equals(c.Value, v)) c.Value = v; }

        void FillCores(HwPage hp, List<Reading> list)
        {
            var cores = Native.PhysicalCores();
            var cpu = list.Where(r => r.Category == "CPU").ToList();
            Func<string, int, Reading> lhm = (type, n) => cpu.FirstOrDefault(r => r.Type == type && Regex.IsMatch(r.Name, @"(^|\s)Core #" + n + @"(\s|$|\()") && !r.Name.Contains("Effective") && r.Value > 0);
            if (hp.CoreGrid.Rows.Count != cores.Count) { hp.CoreGrid.Rows.Clear(); for (int i = 0; i < cores.Count; i++) hp.CoreGrid.Rows.Add("Core " + i, "", "", "", "", "", ""); }
            for (int i = 0; i < cores.Count; i++)
            {
                int n = i + 1;
                var row = hp.CoreGrid.Rows[i];
                var loads = cores[i].Select(lp => cpu.FirstOrDefault(r => r.Type == "Load" && (r.Name == "CPU Core #" + (lp + 1) || r.Name == "CPU " + lp + " (core " + i + ")"))).Where(r => r != null).Select(r => r.Fmt(r.Value)).ToArray();
                Set(row.Cells[1], loads.Length > 0 ? string.Join(" / ", loads) : "-");
                var eff = cpu.FirstOrDefault(r => r.Type == "Clock" && r.Name == "Core #" + n + " (Effective)" && r.Value > 0);
                if (eff == null)
                {
                    var win = cores[i].Select(lp => cpu.FirstOrDefault(r => r.Type == "Clock" && r.Name.StartsWith("CPU " + lp + " (core"))).Where(r => r != null).OrderByDescending(r => r.Value).FirstOrDefault();
                    eff = win;
                }
                Set(row.Cells[2], eff != null ? eff.Fmt(eff.Value) : "-");
                var clk = lhm("Clock", n); Set(row.Cells[3], clk != null ? clk.Fmt(clk.Value) : "-");
                var pw = lhm("Power", n); Set(row.Cells[4], pw != null ? pw.Fmt(pw.Value) : "-");
                var vid = cpu.FirstOrDefault(r => r.Type == "Voltage" && r.Name == "Core #" + n + " VID"); Set(row.Cells[5], vid != null ? vid.Fmt(vid.Value) : "-");
                var t = lhm("Temperature", n) ?? cpu.FirstOrDefault(r => r.Type == "Temperature" && Regex.IsMatch(r.Name, @"^Core\s?" + i + @"\b") && r.Value > 0);
                Set(row.Cells[6], t != null ? t.Fmt(t.Value) : "-");
                row.Cells[6].Style.ForeColor = t != null && t.Value >= 90 ? Theme.Bad : t != null && t.Value >= 80 ? Theme.Warn : Theme.Text;
            }
        }

        void InstallDriver()
        {
            if (PawnIo.Installed)
            {
                MessageBox.Show(this, "The PawnIO sensor driver is already installed.\n\nCPU temperature, per-core power and voltages need the app to run as administrator: use 'Restart as admin' in the sidebar.",
                    "More sensors", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (MessageBox.Show(this, "CPU temperature, per-core power, motherboard voltages and most fans need PawnIO, a free, open-source, signed sensor driver.\n\n" +
                "Download it from PawnIO's official GitHub page and install it now? The download's signature is checked first, then Windows asks for permission.\n\n" +
                "(Alternative: run HWiNFO64 with 'Shared Memory Support' turned on - the app picks it up automatically.)",
                "More sensors", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            string setup = null;
            var log = new List<string>();
            Background("Downloading the sensor driver", () => setup = PawnIo.Download(null, log.Add), () =>
            {
                if (setup == null)
                {
                    if (MessageBox.Show(this, string.Join("\n", log.ToArray()) + "\n\nOpen " + PawnIo.Website + " to download it yourself?", "More sensors",
                        MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                        OpenUrl(PawnIo.Website);
                    return;
                }
                try
                {
                    Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true });
                    statusLabel.Text = "Sensor driver installer opened. Restart the app as administrator when it finishes.";
                }
                catch (Exception ex) { statusLabel.Text = "Sensor driver not installed: " + ex.Message; }
            });
        }

        void ToggleCsv()
        {
            if (csv == null)
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "IsItCooked-sensors-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".csv");
                csvKeys = null;
                csv = new StreamWriter(path);
                statusLabel.Text = "Recording sensors every second to " + path + ". Tip: leave it on while gaming, then read the last lines after a crash.";
            }
            else { var w = csv; csv = null; lock (w) w.Dispose(); statusLabel.Text = "Sensor recording stopped."; }
            foreach (var p in hwPages.Values) p.RecordButton.Text = csv != null ? "● Recording - stop" : "Record to CSV";
        }

        void WriteCsv(List<Reading> list)
        {
            var w = csv;
            if (w == null) return;
            lock (w)
            {
                try
                {
                    if (csvKeys == null)
                    {
                        csvKeys = list.Where(r => r.Value.HasValue).Select(r => r.Key).Distinct().ToList();
                        w.WriteLine("Time," + string.Join(",", list.Where(r => r.Value.HasValue).GroupBy(r => r.Key).Select(g => "\"" + g.First().Device + " / " + g.First().Name + " (" + g.First().Unit + ")\"").ToArray()));
                    }
                    var map = new Dictionary<string, Reading>();
                    foreach (var r in list) map[r.Key] = r;
                    w.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "," + string.Join(",", csvKeys.Select(key => { Reading r; return map.TryGetValue(key, out r) && r.Value.HasValue ? r.Value.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) : ""; }).ToArray()));
                    w.Flush();
                }
                catch { }
            }
        }
    }
}
