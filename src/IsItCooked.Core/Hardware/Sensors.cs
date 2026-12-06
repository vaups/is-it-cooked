// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Management;
using System.Text;

namespace IsItCooked
{
    /// <summary>Effective clock of one logical CPU from Windows performance counters (no driver needed).</summary>
    public class CpuClock : IDisposable
    {
        PerformanceCounter perf, freq;
        DateTime last = DateTime.MinValue;
        double lastValue;

        public CpuClock(int lp)
        {
            try
            {
                string inst = lp < 0 ? "_Total" : "0," + lp;
                perf = new PerformanceCounter("Processor Information", "% Processor Performance", inst, true);
                freq = new PerformanceCounter("Processor Information", "Processor Frequency", inst, true);
                perf.NextValue();
            }
            catch { perf = null; }
        }

        public double Sample()
        {
            if (perf == null) return 0;
            if ((DateTime.Now - last).TotalMilliseconds < 1000) return lastValue;
            last = DateTime.Now;
            try { lastValue = freq.NextValue() * perf.NextValue() / 100.0; } catch { }
            return lastValue;
        }

        public void Dispose() { if (perf != null) { perf.Dispose(); freq.Dispose(); } }
    }

    public class SensorRow
    {
        public string Group, Name, Value, Min, Max;
        public SensorRow(string g, string n, string v) { Group = g; Name = n; Value = v; Min = ""; Max = ""; }
    }

    /// <summary>Collects live readings: CPU load/clocks, RAM, NVIDIA GPU (NVML), drive temps (WMI), and HWiNFO shared memory if running.</summary>
    public class SensorHub : IDisposable
    {
        PerformanceCounter[] load;
        CpuClock[] clocks;
        DateTime lastDisk = DateTime.MinValue;
        List<SensorRow> diskRows = new List<SensorRow>();
        public string HwInfoStatus = "";

        public SensorHub()
        {
            int n = Environment.ProcessorCount;
            load = new PerformanceCounter[n + 1];
            clocks = new CpuClock[n + 1];
            for (int i = 0; i <= n; i++)
            {
                string inst = i == n ? "_Total" : "0," + i;
                try { load[i] = new PerformanceCounter("Processor Information", "% Processor Utility", inst, true); load[i].NextValue(); }
                catch { try { load[i] = new PerformanceCounter("Processor Information", "% Processor Time", inst, true); load[i].NextValue(); } catch { load[i] = null; } }
                clocks[i] = new CpuClock(i == n ? -1 : i);
            }
        }

        public List<SensorRow> Read()
        {
            var rows = new List<SensorRow>();
            int n = Environment.ProcessorCount;
            Func<int, string> ld = i => { try { return load[i] == null ? "?" : Math.Min(100, load[i].NextValue()).ToString("0") + " %"; } catch { return "?"; } };
            rows.Add(new SensorRow("CPU", "Total load", ld(n)));
            rows.Add(new SensorRow("CPU", "Average effective clock", clocks[n].Sample().ToString("N0") + " MHz"));
            for (int i = 0; i < n; i++)
                rows.Add(new SensorRow("CPU", "CPU " + i + " (core " + (i / 2) + ")", ld(i) + " @ " + clocks[i].Sample().ToString("N0") + " MHz"));
            var m = Native.Memory();
            rows.Add(new SensorRow("Memory", "RAM in use", string.Format("{0:0.0} / {1:0.0} GB ({2}%)", (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0, m.ullTotalPhys / 1073741824.0, m.dwMemoryLoad)));
            rows.Add(new SensorRow("Memory", "Commit charge", string.Format("{0:0.0} / {1:0.0} GB", (m.ullTotalPageFile - m.ullAvailPageFile) / 1073741824.0, m.ullTotalPageFile / 1073741824.0)));
            if (Nvml.Available) foreach (var kv in Nvml.Read()) rows.Add(new SensorRow("GPU - " + Nvml.Name, kv.Key, kv.Value));
            else rows.Add(new SensorRow("GPU", "NVIDIA NVML", "not available"));
            if ((DateTime.Now - lastDisk).TotalSeconds > 15) { diskRows = DiskTemps(); lastDisk = DateTime.Now; }
            rows.AddRange(diskRows);
            rows.AddRange(HwInfo.Read(out HwInfoStatus));
            return rows;
        }

        public static List<SensorRow> DiskTemps()
        {
            var r = new List<SensorRow>();
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject pd in s.Get())
                        foreach (ManagementObject rc in pd.GetRelated("MSFT_StorageReliabilityCounter"))
                        {
                            string name = "Disk " + pd["DeviceId"] + " " + pd["FriendlyName"];
                            r.Add(new SensorRow("Drives", name + " temperature", rc["Temperature"] + " °C"));
                            if (rc["Wear"] != null) r.Add(new SensorRow("Drives", name + " wear (life used)", rc["Wear"] + " %"));
                        }
            }
            catch (Exception ex) { r.Add(new SensorRow("Drives", "Drive temperatures", "unavailable (" + ex.Message + ") - run as administrator")); }
            return r;
        }

        public void Dispose()
        {
            foreach (var c in load) if (c != null) c.Dispose();
            foreach (var c in clocks) if (c != null) c.Dispose();
        }
    }

    /// <summary>Reads HWiNFO64's "Shared Memory Support" interface (CPU temps, voltages, fans, VRM, GPU hotspot...).</summary>
    public static class HwInfo
    {
        public static List<SensorRow> Read(out string status)
        {
            var rows = new List<SensorRow>();
            try
            {
                using (var mmf = MemoryMappedFile.OpenExisting("Global\\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read))
                using (var v = mmf.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                {
                    uint sig = v.ReadUInt32(0);
                    if (sig != 0x53695748) { status = "HWiNFO shared memory is inactive (signature " + sig.ToString("X") + ")."; return rows; }
                    uint sOff = v.ReadUInt32(20), sSize = v.ReadUInt32(24), sNum = v.ReadUInt32(28);
                    uint rOff = v.ReadUInt32(32), rSize = v.ReadUInt32(36), rNum = v.ReadUInt32(40);
                    var sensorNames = new List<string>();
                    for (uint i = 0; i < sNum; i++)
                    {
                        long b = sOff + (long)i * sSize;
                        string user = Str(v, b + 8 + 128, 128), orig = Str(v, b + 8, 128);
                        sensorNames.Add(user.Length > 0 ? user : orig);
                    }
                    for (uint i = 0; i < rNum; i++)
                    {
                        long b = rOff + (long)i * rSize;
                        uint type = v.ReadUInt32(b), sIdx = v.ReadUInt32(b + 4);
                        if (type == 0) continue;
                        string label = Str(v, b + 12 + 128, 128); if (label.Length == 0) label = Str(v, b + 12, 128);
                        string unit = Str(v, b + 12 + 256, 16);
                        double val = v.ReadDouble(b + 12 + 256 + 16), mn = v.ReadDouble(b + 12 + 256 + 24), mx = v.ReadDouble(b + 12 + 256 + 32);
                        string g = "HWiNFO - " + (sIdx < sensorNames.Count ? sensorNames[(int)sIdx] : "?");
                        rows.Add(new SensorRow(g, label, Fmt(val, unit)) { Min = Fmt(mn, unit), Max = Fmt(mx, unit) });
                    }
                    status = "HWiNFO: " + rNum + " readings from " + sNum + " sensors.";
                }
            }
            catch (System.IO.FileNotFoundException) { status = "HWiNFO64 not running with Shared Memory Support - CPU temperature/voltages/fans need it (Settings > Shared Memory Support)."; }
            catch (Exception ex) { status = "HWiNFO read failed: " + ex.Message; }
            return rows;
        }

        static string Fmt(double v, string unit) { return (Math.Abs(v) >= 100 ? v.ToString("0") : v.ToString("0.###")) + " " + unit; }

        static string Str(MemoryMappedViewAccessor v, long off, int len)
        {
            var b = new byte[len];
            v.ReadArray(off, b, 0, len);
            int z = Array.IndexOf(b, (byte)0);
            return Encoding.Default.GetString(b, 0, z < 0 ? len : z).Trim();
        }
    }
}
