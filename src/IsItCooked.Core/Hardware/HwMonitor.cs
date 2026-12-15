// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Win32;

namespace IsItCooked
{
    public class Reading
    {
        public string Category;   // CPU, GPU, Memory, Storage, Power, Fans
        public string Device;
        public string Type;       // Temperature, Power, Clock, Voltage, Load, Fan, Control, Data, Level, ...
        public string Name;
        public string Unit = "";
        public double? Value, Min, Max;
        /// <summary>
        /// Only for the CSV recording: left out of the sensor table, the graphs and the report. Either the table shows the
        /// same thing as text in another row ("PCIe lanes" 16 is in "PCIe link" Gen4 x16), or the channel reads nothing
        /// real (<see cref="HwMonitor.HideUnreadable"/>).
        /// </summary>
        public bool RecordOnly;
        /// <summary>From the motherboard's own sensor chips (Super I/O, embedded controller): some of their inputs have nothing wired to them.</summary>
        public bool Board;
        public string Key{ get { return Category + "|" + Device + "|" + Type + "|" + Name; } }

        public string Fmt(double? v)
        {
            if (Type == "Info") return Unit;
            if (!v.HasValue || double.IsNaN(v.Value)) return "-";
            double x = v.Value;
            if (Unit == "bytes")
            {
                if (x >= 1e12) return (x / 1e12).ToString("0.00") + " TB";
                if (x >= 1e9) return (x / 1e9).ToString("0.0") + " GB";
                return (x / 1e6).ToString("0") + " MB";
            }
            if (Unit == "B/s") return x >= 1e6 ? (x / 1e6).ToString("0.0") + " MB/s" : (x / 1e3).ToString("0") + " KB/s";
            string n = Unit == "V" ? x.ToString("0.000") : Unit == "MHz" || Unit == "RPM" || Unit == "h" ? x.ToString("N0") :
                       Math.Abs(x) >= 100 ? x.ToString("0") : x.ToString("0.0");
            return Unit.Length > 0 ? n + " " + Unit : n;
        }
    }

    /// <summary>
    /// Sensor source chain: LibreHardwareMonitorLib (lib\, uses the PawnIO driver for CPU/motherboard sensors when installed)
    /// -> HWiNFO64 shared memory -> Windows performance counters, NVIDIA NVML and WMI. Each layer is optional.
    /// </summary>
    public class HwMonitor : IDisposable
    {
        public bool LhmOk, CpuSensorsOk, PawnIoInstalled;
        public string Status = "", Missing = "";
        object computer;                  // LibreHardwareMonitor.Hardware.Computer, kept as object so a missing DLL can't break startup
        SensorHub fallback;
        readonly Dictionary<string, double[]> minmax = new Dictionary<string, double[]>();
        readonly HashSet<string> spun = new HashSet<string>();   // fans that have turned since the app started

        public HwMonitor()
        {
            PawnIoInstalled = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO") != null;
            try { computer = LhmBridge.Open(); LhmOk = computer != null; }
            catch (Exception ex) { LhmOk = false; Status = "Sensor library unavailable (" + ex.GetType().Name + "); using Windows/NVIDIA readings."; }
            fallback = new SensorHub();
        }

        public List<Reading> Update()
        {
            var list = new List<Reading>();
            if (LhmOk)
            {
                try { list.AddRange(LhmBridge.Read(computer)); }
                catch (Exception ex) { LhmOk = false; Status = "Sensor library stopped: " + ex.Message; }
            }
            var cpuTemp = list.FirstOrDefault(r => r.Category == "CPU" && r.Type == "Temperature" && r.Value.HasValue && r.Value.Value > 0);
            CpuSensorsOk = cpuTemp != null;
            if (LhmOk && !CpuSensorsOk)
                list.RemoveAll(r => r.Category == "CPU" && (r.Type == "Voltage" || ((r.Type == "Temperature" || r.Type == "Power" || r.Type == "Clock" || r.Type == "Factor") && (!r.Value.HasValue || r.Value.Value == 0))));  // VID is a placeholder without the driver

            List<SensorRow> hub = fallback.Read();
            foreach (var r in hub)
            {
                string cat = r.Group == "CPU" ? "CPU" : r.Group == "Memory" ? "Memory" : r.Group.StartsWith("GPU") ? "GPU" : r.Group == "Drives" ? "Storage" : r.Group.StartsWith("HWiNFO") ? Classify(r) : null;
                if (cat == null) continue;
                bool isHw = r.Group.StartsWith("HWiNFO");
                bool use = isHw ? !CpuSensorsOk                                 // HWiNFO fills the gap when the driver is missing
                                : !LhmOk || (cat == "CPU" && !CpuSensorsOk);   // Windows counters: everything without the library, else CPU clocks only
                if (use) list.Add(FromRow(cat, r, isHw));
            }
            AddNvmlLink(list);
            HideUnreadable(list, spun);

            lock (minmax) foreach (var r in list)
            {
                if (!r.Value.HasValue || double.IsNaN(r.Value.Value)) continue;
                double[] mm;
                if (!minmax.TryGetValue(r.Key, out mm)) minmax[r.Key] = mm = new[] { r.Value.Value, r.Value.Value };
                mm[0] = Math.Min(mm[0], r.Value.Value); mm[1] = Math.Max(mm[1], r.Value.Value);
                if (!r.Min.HasValue) r.Min = mm[0];
                if (!r.Max.HasValue) r.Max = mm[1];
            }

            var miss = new List<string>();
            if (!CpuSensorsOk && !list.Any(r => r.Device.StartsWith("HWiNFO") && r.Category == "CPU" && r.Type == "Temperature"))
                miss.Add("CPU temperature");
            if (!list.Any(r => r.Category == "Fans")) miss.Add("fans");
            if (!list.Any(r => r.Category == "Power" && r.Type == "Voltage")) miss.Add("voltages");
            Missing = miss.Count == 0 ? "" : "Missing: " + string.Join(", ", miss.ToArray()) + (PawnIoInstalled ? ". Needs admin." : "");
            return list;
        }

        /// <summary>
        /// "PCIe link" and "Limited by" from NVML on every update: the sensor library has neither, so before they only
        /// showed without it. They go on the card's own device so they sit with its other readings.
        /// </summary>
        static void AddNvmlLink(List<Reading> list)
        {
            try
            {
                if (!Nvml.Available) return;
                var s = Nvml.State();
                if (s == null) return;
                var gpus = list.Where(r => r.Category == "GPU" && r.Device != null).Select(r => r.Device).Distinct().ToList();
                string device = gpus.FirstOrDefault(d => d == Nvml.Name) ?? gpus.FirstOrDefault(d => Nvml.Name.Length > 0 && d.EndsWith(Nvml.Name)) ?? Nvml.Name;
                list.AddRange(NvmlLinkReadings(s, device, list));
            }
            catch { }   // an NVML hiccup must not stop the other sensors
        }

        /// <summary>
        /// The GPU tab's "PCIe link" ("Gen4 x16") and "Limited by" ("Idle") rows, plus their numbers for the CSV recording:
        /// "PCIe gen", "PCIe lanes" and a 0/1 "Limited by: ..." column per reason. Skips a row another source already gives.
        /// </summary>
        internal static List<Reading> NvmlLinkReadings(NvmlState s, string device, IEnumerable<Reading> existing)
        {
            var r = new List<Reading>();
            var mine = (existing ?? new Reading[0]).Where(x => x.Category == "GPU" && x.Device == device).ToList();
            Func<string, bool> has = text => mine.Any(x => (x.Name ?? "").IndexOf(text, StringComparison.OrdinalIgnoreCase) >= 0);
            Func<string, string, double, Reading> number = (type, name, v) => new Reading { Category = "GPU", Device = device, Type = type, Name = name, Value = v, RecordOnly = true };

            if (s.LinkGen > 0 && s.LinkWidth > 0 && !has("PCIe link") && !has("Link Width"))
            {
                r.Add(new Reading { Category = "GPU", Device = device, Type = "Info", Name = "PCIe link", Unit = Nvml.LinkText(s.LinkGen, s.LinkWidth, s.MaxLinkGen, s.MaxLinkWidth, ((s.Reasons ?? 0) & Nvml.IdleReason) != 0) });
                r.Add(number("Link", "PCIe gen", s.LinkGen));
                r.Add(number("Link", "PCIe lanes", s.LinkWidth));
            }
            if (s.Reasons.HasValue && !has("Limited by") && !has("Limiter"))
            {
                r.Add(new Reading { Category = "GPU", Device = device, Type = "Info", Name = "Limited by", Unit = Nvml.LimitText(s.Reasons.Value) });
                foreach (var reason in Nvml.LimitReasons)
                    r.Add(number("Flag", "Limited by: " + reason.Value, (s.Reasons.Value & reason.Key) != 0 ? 1 : 0));
            }
            return r;
        }

        /// <summary>No part of a PC is colder or hotter than this: an empty thermistor header reads -62 or 127 °C.</summary>
        internal const double ColdestReal = 0, HottestReal = 125;

        /// <summary>A board temperature the sensor library has no name for.</summary>
        static readonly System.Text.RegularExpressions.Regex Unnamed = new System.Text.RegularExpressions.Regex(@"^Temperature #\d+$");

        /// <summary>
        /// Marks the channels that read nothing real as <see cref="Reading.RecordOnly"/>: the sensor table, the graphs and
        /// the report leave them out, and the CSV recording keeps its columns.
        /// 1. A temperature below <see cref="ColdestReal"/> or from <see cref="HottestReal"/> up. Limits ("Critical
        ///    Temperature") are settings, not readings, and stay.
        /// 2. A fan header on the board that hasn't turned since the app started: nothing is plugged in, or the library
        ///    can't read the chip. <paramref name="spun"/> remembers the ones that have, so a fan that stops later stays.
        ///    Graphics cards and power supplies report their own fans, and those do stand still: they stay too.
        /// 3. The board's unnamed temperatures ("Temperature #5": often an input nothing is wired to), when it has named ones.
        /// </summary>
        internal static void HideUnreadable(List<Reading> list, HashSet<string> spun)
        {
            foreach (var r in list)
            {
                if (r.RecordOnly || !r.Value.HasValue) continue;
                double v = r.Value.Value;
                string name = r.Name ?? "";
                if (r.Type == "Temperature")
                {
                    bool limit = name.Contains("Limit") || name.Contains("Warning") || name.Contains("Critical");
                    if (!limit && (v < ColdestReal || v >= HottestReal)) r.RecordOnly = true;
                }
                else if (r.Board && r.Type == "Fan")
                {
                    if (v > 0) spun.Add(r.Key);
                    else if (!spun.Contains(r.Key)) r.RecordOnly = true;
                }
            }
            var board = list.Where(r => r.Board && r.Type == "Temperature" && !r.RecordOnly && r.Value.HasValue).ToList();
            if (board.Any(r => !Unnamed.IsMatch(r.Name ?? "")))
                foreach (var r in board.Where(r => Unnamed.IsMatch(r.Name ?? ""))) r.RecordOnly = true;
        }

        /// <summary>
        /// A device name without the junk a half-read memory chip leaves: "G Skill Intl - F5-5200J   ??z  }? (#3)" becomes
        /// "G Skill Intl - F5-5200J (#3)". Real names hold no '?', control characters or U+FFFD, so the word with the first
        /// one goes, and everything after it but the "(#3)".
        /// </summary>
        internal static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            var suffix = System.Text.RegularExpressions.Regex.Match(name, @"\s*\(#\d+\)\s*$");
            string body = suffix.Success ? name.Substring(0, suffix.Index) : name;
            int bad = -1;
            for (int i = 0; i < body.Length && bad < 0; i++)
                if (body[i] == '?' || body[i] == '�' || char.IsControl(body[i])) bad = i;
            if (bad < 0) return name;
            int space = bad > 0 ? body.LastIndexOf(' ', bad - 1) : -1;
            body = (space > 0 ? body.Substring(0, space) : body.Substring(0, bad)).TrimEnd();
            if (body.Length == 0) return name;
            return suffix.Success ? body + " " + suffix.Value.Trim() : body;
        }

        static string Classify(SensorRow r)
        {
            string g = r.Group.ToUpperInvariant(), v = r.Value ?? "";
            if (v.EndsWith("RPM")) return "Fans";
            if (g.Contains("GPU")) return "GPU";
            if (g.Contains("CPU") || g.Contains("CORE")) return "CPU";
            if (g.Contains("DIMM") || g.Contains("MEMORY") || g.Contains("SPD")) return "Memory";
            if (g.Contains("S.M.A.R.T") || g.Contains("DRIVE") || g.Contains("NVME")) return "Storage";
            return "Power";
        }

        static Reading FromRow(string cat, SensorRow r, bool hwinfo)
        {
            var rd = new Reading { Category = cat, Device = hwinfo ? r.Group.Replace("HWiNFO - ", "HWiNFO: ") : (cat == "CPU" ? "Windows counters" : r.Group), Name = r.Name, Type = "Value" };
            string v = (r.Value ?? "").Trim();
            int at = v.LastIndexOf(" @ ");
            if (at > 0) { rd.Type = "Clock"; rd.Name = r.Name + " effective clock"; v = v.Substring(at + 3); }
            var parts = v.Split(' ');
            double d;
            if (parts.Length >= 1 && double.TryParse(parts[0].Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d) && parts.Length <= 3)
            {
                rd.Value = d; rd.Unit = parts.Length > 1 ? parts[1] : "";
                rd.Type = rd.Unit == "°C" ? "Temperature" : rd.Unit == "W" ? "Power" : rd.Unit == "V" ? "Voltage" : rd.Unit == "MHz" ? "Clock" : rd.Unit == "RPM" ? "Fan" : rd.Unit == "%" ? "Load" : rd.Unit == "A" ? "Current" : rd.Type;
                if (hwinfo) { rd.Min = ParseNum(r.Min); rd.Max = ParseNum(r.Max); }
            }
            else { rd.Type = "Info"; rd.Unit = v; }
            return rd;
        }

        static double? ParseNum(string s)
        {
            double d;
            if (s != null && double.TryParse(s.Split(' ')[0].Replace(",", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return null;
        }

        public void ResetMinMax() { lock (minmax) minmax.Clear(); }

        public void Dispose()
        {
            try { if (LhmOk) LhmBridge.Close(computer); } catch { }
            fallback.Dispose();
        }
    }
}
