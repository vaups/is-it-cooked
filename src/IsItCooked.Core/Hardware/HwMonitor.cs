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
        public string Key { get { return Category + "|" + Device + "|" + Type + "|" + Name; } }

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
                miss.Add("CPU temperature and per-core power");
            if (!list.Any(r => r.Category == "Fans")) miss.Add("fan speeds");
            if (!list.Any(r => r.Category == "Power" && r.Type == "Voltage")) miss.Add("motherboard voltages");
            Missing = miss.Count == 0 ? "" : "Not available yet: " + string.Join(", ", miss.ToArray()) + ". " +
                (PawnIoInstalled ? "Run the app as administrator." : "Install the PawnIO driver (button above) or run HWiNFO64 with Shared Memory Support.");
            return list;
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
