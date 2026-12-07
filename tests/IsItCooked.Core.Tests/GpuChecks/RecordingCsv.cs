// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace IsItCooked.Tests
{
    /// <summary>
    /// Test only: turns a 2.0 "Record to CSV" file (<see cref="SensorCsv"/>) into a GPU check, so the real recordings of
    /// section 9 of the plan can be dropped in here as test data. The file keeps only "Device / Name (Unit)" per column, so
    /// each reading's category and type are worked out from the device, name and unit; the recorder then builds the
    /// samples, exactly as it does live. What the 2.0 file lacks (NVML's maximum clock, the power limit, the PCIe maximum)
    /// is given by hand.
    /// </summary>
    static class RecordingCsv
    {
        sealed class Column
        {
            public string Device = "", Name = "", Unit = "", Category = "", Type = "";
        }

        public static GpuCheckFile Read(string text, string mainGpu = null, double? maxClockMhz = null, double? powerLimitW = null,
            int? pcieMaxGen = null, int? pcieMaxLanes = null)
        {
            var lines = (text ?? "").Split('\n').Select(l => l.TrimEnd('\r')).Where(l => l.Trim().Length > 0).ToList();
            if (lines.Count == 0) return new GpuCheckFile();
            var columns = Fields(lines[0]).Skip(1).Select(Parse).ToList();
            if (mainGpu == null) mainGpu = MainGpu(columns);
            foreach (var c in columns) Classify(c, mainGpu);

            GpuCheckRecorder recorder = null;
            DateTime last = default(DateTime);
            foreach (var line in lines.Skip(1))
            {
                var f = Fields(line);
                DateTime time;
                if (f.Count == 0 || !DateTime.TryParseExact(f[0], "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time)) continue;
                if (recorder == null)
                    recorder = new GpuCheckRecorder(new GpuCheckInfo { Gpu = GpuCheckRecorder.CardName(mainGpu), Start = time }, time)
                    {
                        MaxClockMhz = maxClockMhz, PowerLimitW = powerLimitW, PcieMaxGen = pcieMaxGen, PcieMaxLanes = pcieMaxLanes,
                    };
                var readings = new List<Reading>();
                for (int i = 0; i < columns.Count && i + 1 < f.Count; i++)
                {
                    double v;
                    if (!double.TryParse(f[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out v)) continue;   // empty: not read that second
                    var c = columns[i];
                    readings.Add(new Reading { Category = c.Category, Device = c.Device, Type = c.Type, Name = c.Name, Unit = c.Unit, Value = v, RecordOnly = c.Type == "Link" || c.Type == "Flag" });
                }
                recorder.Add(readings, mainGpu, time);
                last = time;
            }
            if (recorder == null) return new GpuCheckFile();
            recorder.Stop(last.AddSeconds(1));
            return recorder.ToFile();
        }

        /// <summary>"NVIDIA GeForce RTX 4080 SUPER / GPU Hot Spot (°C)" into its device, name and unit.</summary>
        static Column Parse(string header)
        {
            var c = new Column();
            string h = header ?? "";
            int slash = h.IndexOf(" / ", StringComparison.Ordinal);
            if (slash >= 0) { c.Device = h.Substring(0, slash); h = h.Substring(slash + 3); }
            int open = h.LastIndexOf(" (", StringComparison.Ordinal);
            if (open >= 0 && h.EndsWith(")", StringComparison.Ordinal)) { c.Unit = h.Substring(open + 2, h.Length - open - 3); h = h.Substring(0, open); }
            c.Name = h;
            return c;
        }

        /// <summary>The card the GPU tab shows first, as <see cref="HardwareSnapshot"/> picks it, among devices with "GPU ..." columns.</summary>
        static string MainGpu(List<Column> columns)
        {
            var devices = columns.Where(c => c.Name.StartsWith("GPU", StringComparison.Ordinal)).Select(c => c.Device).Distinct().ToList();
            return devices.FirstOrDefault(d => d.Contains("NVIDIA") || d.Contains("RTX") || d.Contains("Radeon RX") || d.Contains("Arc")) ?? "";
        }

        static void Classify(Column c, string mainGpu)
        {
            bool cpuLoad = c.Unit == "%" && c.Name.StartsWith("CPU Core", StringComparison.Ordinal);
            c.Category = c.Device == mainGpu ? HardwareSnapshot.Gpu : cpuLoad ? HardwareSnapshot.Cpu : "Other";
            if (c.Name.StartsWith("Limited by: ", StringComparison.Ordinal)) c.Type = "Flag";
            else if (c.Name == "PCIe gen" || c.Name == "PCIe lanes") c.Type = "Link";
            else
                switch (c.Unit)
                {
                    case "%": c.Type = "Load"; break;
                    case "MHz": c.Type = "Clock"; break;
                    case "°C": c.Type = "Temperature"; break;
                    case "W": c.Type = "Power"; break;
                    case "bytes": c.Type = "Data"; break;
                    case "V": c.Type = "Voltage"; break;
                    default: c.Type = "Value"; break;
                }
        }

        /// <summary>One CSV line into its fields; quoted fields may hold commas.</summary>
        static List<string> Fields(string line)
        {
            var fields = new List<string>();
            var sb = new StringBuilder();
            bool quoted = false;
            foreach (char ch in line)
            {
                if (ch == '"') quoted = !quoted;
                else if (ch == ',' && !quoted) { fields.Add(sb.ToString()); sb.Clear(); }
                else sb.Append(ch);
            }
            fields.Add(sb.ToString());
            return fields;
        }
    }
}
