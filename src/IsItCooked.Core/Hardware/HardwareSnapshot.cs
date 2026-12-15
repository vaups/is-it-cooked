// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    /// <summary>One big number on a Hardware tab: label, value, a small line underneath and a tone.</summary>
    public class TileState
    {
        public string Label { get; set; }
        public string Value { get; set; } = "-";
        public string Sub { get; set; } = "";
        public Tone Tone { get; set; } = Tone.Muted;
    }

    /// <summary>One row of the per-core table on the CPU tab.</summary>
    public class CoreRow
    {
        public string Core { get; set; }
        public string Load { get; set; } = "-";
        public string EffectiveClock { get; set; } = "-";
        public string Clock { get; set; } = "-";
        public string Power { get; set; } = "-";
        public string Voltage { get; set; } = "-";
        public string Temperature { get; set; } = "-";
        public Tone TemperatureTone { get; set; } = Tone.Normal;
    }

    /// <summary>
    /// Everything the Hardware tabs and the Overview's Temperatures card show, worked out from one set of sensor readings.
    /// Built on the sensor thread, so the window only has to copy values into its controls.
    /// </summary>
    public class HardwareSnapshot
    {
        public const string Cpu = "CPU", Gpu = "GPU", Memory = "Memory", Storage = "Storage", Power = "Power", Fans = "Fans";
        public static readonly string[] Categories = { Cpu, Gpu, Memory, Storage, Power, Fans };

        public static readonly IReadOnlyDictionary<string, string[]> TileLabels = new Dictionary<string, string[]>
        {
            { Cpu, new[] { "Temperature", "Package power", "Load", "Average clock" } },
            { Gpu, new[] { "Temperature", "Hot spot", "Power", "Load", "VRAM used" } },
            { Memory, new[] { "RAM used", "RAM free", "RAM load", "Committed" } },
            { Storage, new[] { "Hottest drive", "Life left", "Total written" } },
            { Power, new[] { "CPU package", "Graphics card", "CPU + GPU", "+12V rail", "+5V rail", "+3.3V rail" } },
            { Fans, new[] { "Fans spinning", "Fastest fan", "GPU fan" } }
        };

        static readonly string[] TypeOrder = { "Temperature", "Power", "Voltage", "Current", "Clock", "Load", "Fan", "Control", "Flow", "Data", "Level", "Throughput", "Factor", "Info" };

        public List<Reading> Readings { get; private set; }
        /// <summary>The graphics card shown first: a dedicated card when there is one, not the CPU's built-in graphics.</summary>
        public string MainGpu { get; private set; }
        public Dictionary<string, List<TileState>> Tiles { get; } = new Dictionary<string, List<TileState>>();
        /// <summary>The reading each tab graphs until the user picks another one.</summary>
        public Dictionary<string, Reading> DefaultGraph { get; } = new Dictionary<string, Reading>();
        public CardState Temperatures { get; private set; }
        public List<CoreRow> Cores { get; private set; } = new List<CoreRow>();
        /// <summary>The readings behind the tiles that the power watch keeps each second. Null: no such sensor.</summary>
        public Reading CpuTemperature { get; private set; }
        public Reading CpuPower { get; private set; }
        public Reading CpuLoad { get; private set; }
        public Reading GpuTemperature { get; private set; }
        public Reading GpuPower { get; private set; }
        public Reading GpuLoad { get; private set; }
        public Reading Rail12 { get; private set; }
        public Reading Rail5 { get; private set; }
        public Reading Rail33 { get; private set; }

        public static HardwareSnapshot From(List<Reading> list, IList<int[]> physicalCores)
        {
            var s = new HardwareSnapshot { Readings = list ?? new List<Reading>() };
            s.Build(physicalCores ?? new List<int[]>());
            return s;
        }

        /// <summary>The first reading in a category whose name contains one of the names (tried in order) and has a real value.</summary>
        public static Reading Pick(IEnumerable<Reading> list, string category, string type, params string[] names)
        {
            foreach (var n in names)
            {
                var r = list.FirstOrDefault(x => x.Category == category && !x.RecordOnly && (type == null || x.Type == type) && x.Name.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0
                    && x.Value.HasValue && (x.Value.Value > 0 || x.Type == "Load" || x.Type == "Control" || x.Type == "Fan"));
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>Green below <paramref name="warn"/>, amber from it, red from <paramref name="bad"/>.</summary>
        public static Tone Threshold(Reading r, double warn, double bad)
        {
            if (r == null || !r.Value.HasValue) return Tone.Muted;
            return r.Value.Value >= bad ? Tone.Bad : r.Value.Value >= warn ? Tone.Warn : Tone.Good;
        }

        /// <summary>Colour of a value in the sensor table: only temperatures get one.</summary>
        public static Tone ValueTone(Reading r)
        {
            if (r.Type != "Temperature" || !r.Value.HasValue || r.Name.Contains("Warning") || r.Name.Contains("Critical")) return Tone.Normal;
            return r.Value >= 90 ? Tone.Bad : r.Value >= 80 ? Tone.Warn : Tone.Normal;
        }

        static TileState Tile(string label, Reading r, Tone tone)
        {
            if (r == null) return new TileState { Label = label, Value = "n/a", Sub = "", Tone = Tone.Muted };
            return new TileState { Label = label, Value = r.Fmt(r.Value), Sub = "min " + r.Fmt(r.Min) + "   max " + r.Fmt(r.Max), Tone = tone };
        }

        /// <summary>A rail may be this far off its name (the ATX limit) before its tile turns red.</summary>
        public const double RailTolerance = 0.05;
        /// <summary>
        /// A reading further off than this isn't the rail: the PC would have switched off long before. The sensor chip
        /// isn't scaled for this board.
        /// </summary>
        public const double RailPlausible = 0.2;

        /// <summary>"+12V", "+5V" or "+3.3V" by name. The standby rails ("+5VSB", "+3V Standby") are something else.</summary>
        internal static bool IsRail(string name, double volts)
        {
            string n = (name ?? "").Replace(" ", "");
            if (n.IndexOf("Standby", StringComparison.OrdinalIgnoreCase) >= 0 || n.EndsWith("SB", StringComparison.OrdinalIgnoreCase)) return false;
            string v = volts.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "V";
            return n.StartsWith("+" + v, StringComparison.OrdinalIgnoreCase) || n.StartsWith(v, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// A power supply rail as the motherboard measures it (or the power supply itself, if it has a data cable), or null.
        /// Most boards have +12V; many leave +5V out; a power supply without a data cable reports nothing at all.
        /// </summary>
        public static Reading Rail(IEnumerable<Reading> list, double volts)
        {
            return list.FirstOrDefault(r => r.Category == Power && r.Type == "Voltage" && !r.RecordOnly && r.Value.HasValue && IsRail(r.Name, volts)
                && Math.Abs(r.Value.Value - volts) <= volts * RailPlausible);
        }

        static TileState RailTile(string label, Reading r, double volts)
        {
            return Tile(label, r, r == null ? Tone.Muted : Math.Abs(r.Value.Value - volts) > volts * RailTolerance ? Tone.Bad : Tone.Good);
        }

        /// <summary>"29°": whole degrees, for the Overview card.</summary>
        static string Degrees(Reading r) { return Math.Round(r.Value.Value).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "°"; }

        static TileState Text(string label, string value, string sub, Tone tone)
        {
            return new TileState { Label = label, Value = value, Sub = sub, Tone = tone };
        }

        void Build(IList<int[]> physicalCores)
        {
            var list = Readings;
            var gpuDevices = list.Where(r => r.Category == Gpu).Select(r => r.Device).Distinct().ToList();
            MainGpu = gpuDevices.FirstOrDefault(d => d != null && (d.Contains("NVIDIA") || d.Contains("RTX") || d.Contains("Radeon RX") || d.Contains("Arc"))) ?? gpuDevices.FirstOrDefault();
            var gpu = list.Where(r => r.Category != Gpu || r.Device == MainGpu).ToList();

            var cpuT = Pick(list, Cpu, "Temperature", "Tctl", "Tdie", "Package", "CPU (Tctl", "Core");
            var cpuP = Pick(list, Cpu, "Power", "Package", "CPU Package");
            var cpuLoad = Pick(list, Cpu, "Load", "CPU Total", "Total load");
            var gpuT = Pick(gpu, Gpu, "Temperature", "GPU Core", "Temperature");
            var gpuP = Pick(gpu, Gpu, "Power", "GPU Package", "Power", "GPU power");
            var hot = Pick(gpu, Gpu, "Temperature", "Hot Spot");
            var gpuLoad = Pick(gpu, Gpu, "Load", "GPU Core", "GPU load");
            CpuTemperature = cpuT; CpuPower = cpuP; CpuLoad = cpuLoad; GpuTemperature = gpuT; GpuPower = gpuP; GpuLoad = gpuLoad;
            Rail12 = Rail(list, 12); Rail5 = Rail(list, 5); Rail33 = Rail(list, 3.3);

            Tiles[Cpu] = new List<TileState>
            {
                Tile("Temperature", cpuT, Threshold(cpuT, 80, 90)),
                Tile("Package power", cpuP, Tone.Normal),
                Tile("Load", cpuLoad, Tone.Normal),
                Tile("Average clock", Pick(list, Cpu, "Clock", "Average Effective", "Average effective clock", "Cores (Average)"), Tone.Normal)
            };
            DefaultGraph[Cpu] = cpuT ?? cpuLoad;

            Tiles[Gpu] = new List<TileState>
            {
                Tile("Temperature", gpuT, Threshold(gpuT, 80, 88)),
                Tile("Hot spot", hot, Threshold(hot, 95, 105)),
                Tile("Power", gpuP, Tone.Normal),
                Tile("Load", gpuLoad, Tone.Normal),
                Tile("VRAM used", Pick(gpu, Gpu, null, "GPU Memory Used", "VRAM used"), Tone.Normal)
            };
            DefaultGraph[Gpu] = gpuT ?? gpuLoad;

            var ramLoad = list.FirstOrDefault(r => r.Category == Memory && r.Device == "Total Memory" && r.Type == "Load");
            Tiles[Memory] = new List<TileState>
            {
                Tile("RAM used", Pick(list, Memory, "Data", "Memory Used"), Tone.Normal),
                Tile("RAM free", Pick(list, Memory, "Data", "Memory Available"), Tone.Normal),
                Tile("RAM load", ramLoad, ramLoad != null && ramLoad.Value > 90 ? Tone.Warn : Tone.Normal),
                Tile("Committed", list.FirstOrDefault(r => r.Category == Memory && r.Device == "Virtual Memory" && r.Name == "Memory Used"), Tone.Normal)
            };
            DefaultGraph[Memory] = ramLoad;

            var driveTemps = list.Where(r => r.Category == Storage && !r.RecordOnly && r.Type == "Temperature" && r.Name == "Temperature" && r.Value > 0).OrderByDescending(r => r.Value).ToList();
            var hottest = driveTemps.FirstOrDefault();
            var life = list.Where(r => r.Category == Storage && r.Name == "Life" && r.Value.HasValue).OrderBy(r => r.Value).FirstOrDefault();
            var written = list.Where(r => r.Category == Storage && r.Name == "Data Written" && r.Value.HasValue).ToList();
            var writtenSum = new Reading { Unit = "bytes", Value = written.Sum(r => r.Value.Value) };
            Tiles[Storage] = new List<TileState>
            {
                hottest != null ? Text("Hottest drive", hottest.Fmt(hottest.Value), hottest.Device, Threshold(hottest, 60, 70)) : Tile("Hottest drive", null, Tone.Muted),
                life != null ? Text("Life left", life.Fmt(life.Value), life.Device, life.Value < 20 ? Tone.Bad : life.Value < 50 ? Tone.Warn : Tone.Good) : Tile("Life left", null, Tone.Muted),
                written.Count > 0 ? Text("Total written", writtenSum.Fmt(writtenSum.Value), "", Tone.Normal) : Tile("Total written", null, Tone.Muted)
            };
            DefaultGraph[Storage] = hottest;

            Tiles[Power] = new List<TileState>
            {
                Tile("CPU package", cpuP, Tone.Normal),
                Tile("Graphics card", gpuP, Tone.Normal),
                cpuP != null || gpuP != null
                    ? Text("CPU + GPU", ((cpuP != null ? cpuP.Value.Value : 0) + (gpuP != null ? gpuP.Value.Value : 0)).ToString("0") + " W",
                        cpuP == null ? "GPU only" : "", Tone.Normal)
                    : Tile("CPU + GPU", null, Tone.Muted),
                RailTile("+12V rail", Rail12, 12),
                RailTile("+5V rail", Rail5, 5),
                RailTile("+3.3V rail", Rail33, 3.3)
            };
            DefaultGraph[Power] = cpuP ?? gpuP;

            var fans = list.Where(r => r.Category == Fans && r.Type == "Fan" && !r.RecordOnly).ToList();
            var fastest = fans.OrderByDescending(f => f.Value ?? 0).FirstOrDefault();
            var gpuFan = list.FirstOrDefault(r => r.Category == Fans && r.Type == "Control" && r.Device == MainGpu);
            Tiles[Fans] = new List<TileState>
            {
                Text("Fans spinning", fans.Count(f => f.Value > 0) + " of " + fans.Count, "", Tone.Normal),
                fastest != null ? Text("Fastest fan", fastest.Fmt(fastest.Value), fastest.Name, Tone.Normal) : Tile("Fastest fan", null, Tone.Muted),
                Tile("GPU fan", gpuFan, Tone.Normal)
            };
            DefaultGraph[Fans] = fastest ?? gpuFan;

            // The live Temperatures card on the Overview: CPU and GPU, plus a drive once it runs warm. Hot spot and the rest
            // are on the Hardware tabs.
            int level = 0; var parts = new List<string>();
            if (cpuT != null) { parts.Add("CPU " + Degrees(cpuT)); level = Math.Max(level, cpuT.Value >= 90 ? 3 : cpuT.Value >= 80 ? 2 : 0); }
            if (gpuT != null) { parts.Add("GPU " + Degrees(gpuT)); level = Math.Max(level, gpuT.Value >= 88 ? 3 : gpuT.Value >= 80 ? 2 : 0); }
            if (hottest != null && hottest.Value >= 60) { parts.Add("Drive " + Degrees(hottest)); level = Math.Max(level, hottest.Value >= 70 ? 3 : 2); }
            Temperatures = new CardState(HealthSummary.Temperatures, parts.Count == 0 ? Levels.Unknown : level, parts.Count == 0 ? "No data" : string.Join(" · ", parts),
                cpuT == null ? "CPU: turn on" : "", cpuT == null ? PageIds.Hardware + "/cpu" : null);

            Cores = BuildCores(physicalCores);
        }

        List<CoreRow> BuildCores(IList<int[]> cores)
        {
            var cpu = Readings.Where(r => r.Category == Cpu && !r.RecordOnly).ToList();
            Func<string, int, Reading> lhm = (type, n) => cpu.FirstOrDefault(r => r.Type == type && Regex.IsMatch(r.Name, @"(^|\s)Core #" + n + @"(\s|$|\()") && !r.Name.Contains("Effective") && r.Value > 0);
            Func<Reading, string> fmt = r => r != null ? r.Fmt(r.Value) : "-";
            var rows = new List<CoreRow>();
            for (int i = 0; i < cores.Count; i++)
            {
                int n = i + 1, core = i;
                var loads = cores[i].Select(lp => cpu.FirstOrDefault(r => r.Type == "Load" && (r.Name == "CPU Core #" + (lp + 1) || r.Name == "CPU " + lp + " (core " + core + ")")))
                    .Where(r => r != null).Select(r => r.Fmt(r.Value)).ToArray();
                // Effective clock from the sensor library, else the busiest thread's clock from Windows' counters.
                var eff = cpu.FirstOrDefault(r => r.Type == "Clock" && r.Name == "Core #" + n + " (Effective)" && r.Value > 0)
                    ?? cores[i].Select(lp => cpu.FirstOrDefault(r => r.Type == "Clock" && r.Name.StartsWith("CPU " + lp + " (core"))).Where(r => r != null).OrderByDescending(r => r.Value).FirstOrDefault();
                var vid = cpu.FirstOrDefault(r => r.Type == "Voltage" && r.Name == "Core #" + n + " VID");
                var t = lhm("Temperature", n) ?? cpu.FirstOrDefault(r => r.Type == "Temperature" && Regex.IsMatch(r.Name, @"^Core\s?" + core + @"\b") && r.Value > 0);
                rows.Add(new CoreRow
                {
                    Core = "Core " + i,
                    Load = loads.Length > 0 ? string.Join(" / ", loads) : "-",
                    EffectiveClock = fmt(eff),
                    Clock = fmt(lhm("Clock", n)),
                    Power = fmt(lhm("Power", n)),
                    Voltage = fmt(vid),
                    Temperature = fmt(t),
                    TemperatureTone = t != null && t.Value >= 90 ? Tone.Bad : t != null && t.Value >= 80 ? Tone.Warn : Tone.Normal
                });
            }
            return rows;
        }

        /// <summary>
        /// The rows of a tab's sensor table: grouped by device in the order the devices first appear, then by kind of sensor
        /// (temperatures first), then by name with numbers in numeric order. GPU puts the main card first; Power adds the
        /// CPU and GPU power readings. Each sensor appears once. Readings kept only for the CSV recording are left out: their
        /// text row is there ("PCIe link", "Limited by").
        /// </summary>
        public List<Reading> RowsFor(string category)
        {
            var shown = Readings.Where(r => !r.RecordOnly).ToList();
            var rows = shown.Where(r => r.Category == category && (category != Gpu || r.Device == MainGpu)).ToList();
            if (category == Gpu) rows.AddRange(shown.Where(r => r.Category == Gpu && r.Device != MainGpu));
            if (category == Power) rows.AddRange(shown.Where(r => (r.Category == Cpu || r.Category == Gpu) && r.Type == "Power"));
            var deviceOrder = new Dictionary<string, int>();
            foreach (var r in rows) if (!deviceOrder.ContainsKey(r.Device ?? "")) deviceOrder[r.Device ?? ""] = deviceOrder.Count;
            var seen = new HashSet<string>();
            return rows.Where(r => seen.Add(r.Key))
                .OrderBy(r => deviceOrder[r.Device ?? ""])
                .ThenBy(r => { int i = Array.IndexOf(TypeOrder, r.Type); return i < 0 ? 99 : i; })
                .ThenBy(r => Regex.Replace(r.Name ?? "", @"\d+", m => m.Value.PadLeft(6, '0')))
                .ToList();
        }
    }
}
