// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;

namespace IsItCooked
{
    public static class SystemInfo
    {
        public static DateTime BiosDate = DateTime.MinValue;
        public static bool HasIgpu;
        /// <summary>"NVIDIA", "AMD", "Intel" or null: who made the main GPU (see Vendors.Gpu).</summary>
        public static string GpuVendor;
        /// <summary>"AMD", "Intel" or null.</summary>
        public static string CpuVendor;
        /// <summary>The RAM runs at its stock speed (see <see cref="RamSpeed.AtStock"/>): EXPO/XMP is off.</summary>
        public static bool RamAtStock;

        static int Number(object o) { try { return o == null ? 0 : System.Convert.ToInt32(o); } catch { return 0; } }

        internal static IEnumerable<ManagementObject> Wmi(string query, string ns = "root\\cimv2")
        {
            var list = new List<ManagementObject>();
            try { using (var s = new ManagementObjectSearcher(ns, query)) foreach (ManagementObject o in s.Get()) list.Add(o); } catch { }
            return list;
        }

        public static string Run(string exe, string args)
        {
            try
            {
                var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
                using (var p = Process.Start(psi)) { string o = p.StandardOutput.ReadToEnd(); p.WaitForExit(15000); return o; }
            }
            catch (Exception ex) { return "(" + ex.Message + ")"; }
        }

        public static string Inventory()
        {
            var sb = new StringBuilder();
            foreach (var o in Wmi("SELECT Caption, Version, LastBootUpTime FROM Win32_OperatingSystem"))
                sb.AppendLine("Windows   : " + o["Caption"] + " " + o["Version"] + "   (up since " + ManagementDateTimeConverter.ToDateTime(o["LastBootUpTime"].ToString()) + ")");
            CpuVendor = null;
            foreach (var o in Wmi("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
            {
                CpuVendor = CpuVendor ?? Vendors.Cpu(o["Name"] as string);
                sb.AppendLine("CPU       : " + o["Name"].ToString().Trim() + "  (" + o["NumberOfCores"] + " cores / " + o["NumberOfLogicalProcessors"] + " threads)");
            }
            foreach (var o in Wmi("SELECT Manufacturer, Product FROM Win32_BaseBoard")) sb.AppendLine("Board     : " + o["Manufacturer"] + " " + o["Product"]);
            foreach (var o in Wmi("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
            {
                try { BiosDate = ManagementDateTimeConverter.ToDateTime(o["ReleaseDate"].ToString()); } catch { }
                sb.AppendLine("BIOS      : " + o["SMBIOSBIOSVersion"] + "  (" + BiosDate.ToString("yyyy-MM-dd") + ")");
            }
            var mods = Wmi("SELECT Manufacturer, PartNumber, Capacity, ConfiguredClockSpeed FROM Win32_PhysicalMemory").ToList();
            long total = mods.Sum(o => Convert.ToInt64(o["Capacity"]));
            sb.AppendLine(string.Format("RAM       : {0} GB = {1} x {2}  @ {3} MT/s", total >> 30, mods.Count,
                string.Join(" / ", mods.Select(o => (Convert.ToInt64(o["Capacity"]) >> 30) + "GB " + o["Manufacturer"] + " " + o["PartNumber"].ToString().Trim()).Distinct().ToArray()),
                mods.Count > 0 ? mods[0]["ConfiguredClockSpeed"] : "?"));
            // A query of its own: Windows before 10 has no SMBIOSMemoryType, and the line above must still work there.
            var speeds = Wmi("SELECT PartNumber, ConfiguredClockSpeed, Speed, SMBIOSMemoryType FROM Win32_PhysicalMemory").ToList();
            RamAtStock = speeds.Count > 0 && speeds.All(o => RamSpeed.AtStock(Number(o["ConfiguredClockSpeed"]), Number(o["Speed"]),
                (o["PartNumber"] ?? "").ToString(), Number(o["SMBIOSMemoryType"])));
            HasIgpu = false;
            var gpuNames = new List<string>();
            foreach (var o in Wmi("SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController"))
            {
                string name = o["Name"].ToString();
                gpuNames.Add(name);
                if (name.Contains("Radeon(TM) Graphics") || name.Contains("UHD Graphics") || name.Contains("Iris")) HasIgpu = true;
                DateTime dd = DateTime.MinValue; try { dd = ManagementDateTimeConverter.ToDateTime(o["DriverDate"].ToString()); } catch { }
                sb.AppendLine("GPU       : " + name + "  driver " + o["DriverVersion"] + " (" + dd.ToString("yyyy-MM-dd") + ")" + (name.Contains("NVIDIA") && Nvml.Available ? "  = GeForce " + Nvml.Driver : ""));
            }
            GpuVendor = Vendors.Gpu(gpuNames);
            foreach (var o in Wmi("SELECT VirtualizationBasedSecurityStatus, SecurityServicesRunning FROM Win32_DeviceGuard", "root\\Microsoft\\Windows\\DeviceGuard"))
            {
                var run = o["SecurityServicesRunning"] as uint[];
                sb.AppendLine("Security  : VBS " + (Convert.ToInt32(o["VirtualizationBasedSecurityStatus"]) == 2 ? "running" : "off") + (run != null && run.Contains(2u) ? ", Memory Integrity (HVCI) on" : ""));
            }
            string plan = Run("powercfg.exe", "/getactivescheme");
            int i = plan.IndexOf('(');
            sb.AppendLine("Power plan: " + (i > 0 ? plan.Substring(i).Trim() : plan.Trim()));
            return sb.ToString();
        }

        /// <summary>Gathers what the findings need from this PC (call Inventory first: it reads the BIOS date, the iGPU and who made the GPU and CPU), then applies FindingRules for the default range.</summary>
        public static List<Finding> Findings(List<CrashEvent> ev, List<DriveRow> drives, List<DumpInfo> dumps)
        {
            return FindingRules.Evaluate(Inputs(ev, drives, dumps));
        }

        /// <summary>Everything FindingRules looks at, read from this PC. The time range is left at the default; set Since to change it.</summary>
        public static FindingInputs Inputs(List<CrashEvent> ev, List<DriveRow> drives, List<DumpInfo> dumps)
        {
            var x = new FindingInputs
            {
                Events = ev, Drives = drives, Dumps = dumps,
                BootConfig = Run("bcdedit.exe", "/enum {current}"),
                BiosDate = BiosDate, HasIgpu = HasIgpu, GpuVendor = GpuVendor, CpuVendor = CpuVendor, RamAtStock = RamAtStock,
                RunningDrivers = Wmi("SELECT Name FROM Win32_SystemDriver WHERE State='Running'").Select(o => o["Name"].ToString()).ToList(),
                Gpu = GpuQuickChecks.Read()
            };
            // The running watch's own file is in there too: it ends now, after every restart, so it matches none.
            try { x.PowerCuts = PowerWatch.Cuts(ev, PowerWatchStore.Tails(), EventScanner.AnyBetween); }
            catch { }
            try { x.LiveKernelReportBytes = new DirectoryInfo(@"C:\Windows\LiveKernelReports").EnumerateFiles("*", SearchOption.AllDirectories).Sum(i => i.Length); }
            catch { }
            try { var hib = new FileInfo(@"C:\hiberfil.sys"); if (hib.Exists) x.HiberfilBytes = hib.Length; }
            catch { }
            return x;
        }
    }
}
