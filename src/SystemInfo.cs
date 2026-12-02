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
    public class Finding
    {
        public int Level;      // 0 OK, 1 info, 2 warning, 3 problem
        public string Area, Title, Detail;
        public Finding(int level, string area, string title, string detail) { Level = level; Area = area; Title = title; Detail = detail; }
        public string Icon { get { return Level == 0 ? "OK" : Level == 1 ? "info" : Level == 2 ? "WARN" : "PROBLEM"; } }
    }

    public static class SystemInfo
    {
        public static DateTime BiosDate = DateTime.MinValue;
        public static bool HasIgpu;

        static IEnumerable<ManagementObject> Wmi(string query, string ns = "root\\cimv2")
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
            foreach (var o in Wmi("SELECT Name, NumberOfCores, NumberOfLogicalProcessors FROM Win32_Processor"))
                sb.AppendLine("CPU       : " + o["Name"].ToString().Trim() + "  (" + o["NumberOfCores"] + " cores / " + o["NumberOfLogicalProcessors"] + " threads)");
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
            HasIgpu = false;
            foreach (var o in Wmi("SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController"))
            {
                string name = o["Name"].ToString();
                if (name.Contains("Radeon(TM) Graphics") || name.Contains("UHD Graphics") || name.Contains("Iris")) HasIgpu = true;
                DateTime dd = DateTime.MinValue; try { dd = ManagementDateTimeConverter.ToDateTime(o["DriverDate"].ToString()); } catch { }
                sb.AppendLine("GPU       : " + name + "  driver " + o["DriverVersion"] + " (" + dd.ToString("yyyy-MM-dd") + ")" + (name.Contains("NVIDIA") && Nvml.Available ? "  = GeForce " + Nvml.Driver : ""));
            }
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

        public static List<Finding> Findings(List<CrashEvent> ev, List<DriveRow> drives, List<DumpInfo> dumps)
        {
            var f = new List<Finding>();
            DateTime d90 = DateTime.Now.AddDays(-90), d180 = DateTime.Now.AddDays(-180);

            var bsods = ev.Where(e => e.Source == "Microsoft-Windows-WER-SystemErrorReporting" && e.Id == 1001 && e.Time > d180).ToList();
            var gpuDumps = dumps.Where(d => d.FaultModule != null && d.FaultModule.StartsWith("nv", StringComparison.OrdinalIgnoreCase)).ToList();
            if (bsods.Count > 0)
                f.Add(new Finding(3, "Crashes", bsods.Count + " blue screen(s) in the last 180 days",
                    string.Join("; ", bsods.Select(b => b.Time.ToString("yyyy-MM-dd HH:mm") + " " + b.Summary).ToArray()) +
                    (gpuDumps.Count > 0 ? ". Crash dump points at the NVIDIA driver (" + gpuDumps[0].FaultLabel + ")." : "")));
            else f.Add(new Finding(0, "Crashes", "No blue screens in the last 180 days", ""));

            var hard = ev.Where(e => e.Source == "Microsoft-Windows-Kernel-Power" && e.Time > d180 && !e.Summary.StartsWith("Rebooted after")).ToList();
            if (hard.Count > 0)
                f.Add(new Finding(hard.Count > 1 ? 3 : 2, "Crashes", hard.Count + " hard reset / power-loss event(s) without a crash dump (180 days)",
                    "Usually a frozen PC that was power-cycled, a power cut, or the PSU tripping. Times: " + string.Join(", ", hard.Select(h => h.Time.ToString("yyyy-MM-dd HH:mm")).ToArray())));

            var gpu = ev.Where(e => e.Time > d180 && (e.Category == "GPU" || (e.Category == "GPU live dump" && e.Severity >= 2))).ToList();
            var black = ev.Count(e => e.Time > d180 && e.Category == "GPU live dump" && (e.Id == 0x1B8 || e.Id == 0x1A8));
            if (gpu.Count > 0 || black > 0)
                f.Add(new Finding(3, "GPU", gpu.Count + " GPU hang/driver error(s) and " + black + " black-screen capture(s) in 180 days",
                    "TDRs (0x141), NVIDIA driver errors and black screens point at the GPU path: driver, GPU clocks/undervolt, 12V power cable, or system RAM instability. Last: " +
                    (gpu.Count > 0 ? gpu.Max(e => e.Time).ToString("yyyy-MM-dd") : "-")));

            int whea = ev.Count(e => e.Category == "Hardware");
            f.Add(whea > 0 ? new Finding(3, "Hardware", whea + " WHEA hardware error(s) logged", "CPU/memory-controller/PCIe errors. Check the Crashes tab for details.")
                           : new Finding(0, "Hardware", "No WHEA hardware errors logged", "No machine-check or PCIe errors were reported by the CPU."));

            int disk = ev.Count(e => e.Category == "Disk" && e.Time > d180);
            f.Add(disk > 0 ? new Finding(2, "Drives", disk + " disk/storage warning(s) in 180 days", "See the Crashes tab (category Disk).")
                           : new Finding(0, "Drives", "No disk, NTFS or NVMe errors logged", ""));

            foreach (var r in drives)
            {
                if (r.Health != null && r.Health != "Healthy") f.Add(new Finding(3, "Drives", r.Letter + " reports health: " + r.Health, r.Disk));
                double pct = r.SizeGB > 0 ? r.FreeGB / r.SizeGB * 100 : 100;
                if (pct < 10) f.Add(new Finding(2, "Drives", string.Format("{0} is {1:0}% full ({2:0} GB free)", r.Letter, 100 - pct, r.FreeGB),
                    "SSDs slow down and Windows updates/restore points fail when nearly full. Keep at least 10-15% free."));
                if (r.WriteProblem) f.Add(new Finding(3, "Drives", r.Letter + "\\ is not writable by normal apps", r.UserWrite +
                    ". Fix (admin PowerShell): icacls " + r.Letter + "\\ /grant \"*S-1-5-11:(OI)(CI)M\""));
                int t; if (int.TryParse((r.Temp ?? "").Split(' ')[0], out t) && t >= 65) f.Add(new Finding(2, "Drives", r.Letter + " is running hot (" + r.Temp + ")", r.Disk));
            }

            string bcd = Run("bcdedit.exe", "/enum {current}").ToLowerInvariant();
            var tweaks = new[] { "useplatformtick", "disabledynamictick", "useplatformclock" }.Where(k => bcd.Contains(k)).ToList();
            if (tweaks.Count > 0)
                f.Add(new Finding(2, "Windows", "Boot timer tweaks set: " + string.Join(", ", tweaks.ToArray()),
                    "These 'gaming tweaks' force the clock interrupt onto a platform timer (that is the HAL event 17 warning) and usually hurt more than help. " +
                    "Revert (admin): " + string.Join(" ; ", tweaks.Select(k => "bcdedit /deletevalue " + k).ToArray())));

            if (BiosDate != DateTime.MinValue && BiosDate < DateTime.Now.AddMonths(-9))
                f.Add(new Finding(2, "Firmware", "BIOS is from " + BiosDate.ToString("yyyy-MM-dd"), "Newer BIOS/AGESA releases often fix memory, PCIe and stability issues. Check the board's support page."));
            if (HasIgpu) f.Add(new Finding(1, "GPU", "CPU integrated graphics is enabled alongside the dedicated GPU",
                "If no monitor is plugged into the motherboard, disabling it in BIOS (IGD/Integrated Graphics) removes a variable for black screens and frees ~2 GB of reserved RAM."));

            try
            {
                long lkr = new DirectoryInfo(@"C:\Windows\LiveKernelReports").EnumerateFiles("*", SearchOption.AllDirectories).Sum(x => x.Length);
                if (lkr > (1L << 30)) f.Add(new Finding(2, "Drives", string.Format("{0:0.0} GB of old GPU/kernel diagnostic dumps", lkr / 1073741824.0), @"C:\Windows\LiveKernelReports can be cleaned up with Disk Cleanup (System error memory dump files) once you no longer need them."));
            }
            catch { }
            try
            {
                var hib = new FileInfo(@"C:\hiberfil.sys");
                if (hib.Exists && hib.Length > (8L << 30)) f.Add(new Finding(1, "Drives", string.Format("hiberfil.sys uses {0:0.0} GB on C:", hib.Length / 1073741824.0), "If you never use Hibernate: 'powercfg /h off' (admin) frees it."));
            }
            catch { }

            var hwDrivers = Wmi("SELECT Name FROM Win32_SystemDriver WHERE State='Running'").Select(o => o["Name"].ToString())
                .Where(n => new[] { "gdrv", "GVCIDrv", "MSIO", "CTIIO", "CorsairLLAccess", "cpuz", "RyzenMaster", "inpout", "WinRing0", "RTCore", "NTIOLib", "HwRwDrv", "AsIO", "GLCKIO", "EneIo" }
                .Any(k => n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            if (hwDrivers.Count >= 3)
                f.Add(new Finding(2, "Software", hwDrivers.Count + " low-level hardware-access drivers are loaded (RGB / monitoring / tuning tools)",
                    string.Join(", ", hwDrivers.ToArray()) + ". Several tools polling the same SMBus/sensors at once is a known source of hangs and instability; keep one monitoring + one RGB tool."));
            return f.OrderByDescending(x => x.Level).ToList();
        }
    }
}
