// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>Everything the findings look at. SystemInfo.Findings gathers it from the PC; tests build it by hand.</summary>
    public class FindingInputs
    {
        public DateTime Now = DateTime.Now;
        public List<CrashEvent> Events = new List<CrashEvent>();
        public List<DriveRow> Drives = new List<DriveRow>();
        public List<DumpInfo> Dumps = new List<DumpInfo>();
        /// <summary>Output of "bcdedit /enum {current}" (any case).</summary>
        public string BootConfig = "";
        public DateTime BiosDate = DateTime.MinValue;
        public bool HasIgpu;
        /// <summary>Total size of C:\Windows\LiveKernelReports, or -1 when it couldn't be read.</summary>
        public long LiveKernelReportBytes = -1;
        /// <summary>Size of C:\hiberfil.sys, or -1 when there is none.</summary>
        public long HiberfilBytes = -1;
        /// <summary>Names of the kernel drivers that are running.</summary>
        public List<string> RunningDrivers = new List<string>();
        /// <summary>Only events and crash dumps from here on count. Null: the last 180 days.</summary>
        public DateTime? Since;

        /// <summary>A copy that looks at another time range (the PC isn't read again).</summary>
        public FindingInputs WithRange(DateTime since)
        {
            var copy = (FindingInputs)MemberwiseClone();
            copy.Since = since;
            return copy;
        }
    }

    /// <summary>
    /// The rules behind the Overview cards and "What we found". No I/O here: same inputs, same findings.
    /// Titles are short facts ("1 blue screen", "C: 95% full"): the time range is on screen already. Details say what it
    /// means and what to do; the app shows them on click, the saved report in full.
    /// </summary>
    public static class FindingRules
    {
        /// <summary>Low-level hardware-access drivers installed by RGB, monitoring and tuning tools.</summary>
        static readonly string[] HardwareAccessDrivers =
            { "gdrv", "GVCIDrv", "MSIO", "CTIIO", "CorsairLLAccess", "cpuz", "RyzenMaster", "inpout", "WinRing0", "RTCore", "NTIOLib", "HwRwDrv", "AsIO", "GLCKIO", "EneIo" };

        /// <summary>Boot options that some "gaming tweak" guides set.</summary>
        static readonly string[] TimerTweaks = { "useplatformtick", "disabledynamictick", "useplatformclock" };

        /// <summary>Returns the findings, worst first.</summary>
        public static List<Finding> Evaluate(FindingInputs x)
        {
            var f = new List<Finding>();
            DateTime since = x.Since ?? x.Now.AddDays(-180);
            var ev = (x.Events ?? new List<CrashEvent>()).Where(e => e.Time >= since).ToList();
            var dumps = (x.Dumps ?? new List<DumpInfo>()).Where(d => (d.CrashTime ?? d.FileTime) >= since).ToList();

            var bsods = ev.Where(e => e.Source == "Microsoft-Windows-WER-SystemErrorReporting" && e.Id == 1001).ToList();
            var gpuDumps = dumps.Where(d => d.FaultModule != null && d.FaultModule.StartsWith("nv", StringComparison.OrdinalIgnoreCase)).ToList();
            if (bsods.Count > 0)
                f.Add(new Finding(3, "Crashes", Dates.Count(bsods.Count, "blue screen"),
                    string.Join("; ", bsods.Select(b => b.Time.ToString("yyyy-MM-dd HH:mm") + " " + b.Summary).ToArray()) +
                    (gpuDumps.Count > 0 ? ". Crash dump points at the NVIDIA driver (" + gpuDumps[0].FaultLabel + ")." : "")));
            else f.Add(new Finding(0, "Crashes", "No blue screens", ""));

            var hard = ev.Where(e => e.Source == "Microsoft-Windows-Kernel-Power" && !(e.Summary ?? "").StartsWith("Rebooted after")).ToList();
            if (hard.Count > 0)
                f.Add(new Finding(hard.Count > 1 ? 3 : 2, "Crashes", Dates.Count(hard.Count, "hard reset"),
                    "Restarts without a crash dump: a frozen PC that was switched off, a power cut, or the power supply tripping. " +
                    "Times: " + string.Join(", ", hard.Select(h => h.Time.ToString("yyyy-MM-dd HH:mm")).ToArray())));

            var gpu = ev.Where(e => (e.Category == "GPU" || (e.Category == "GPU live dump" && e.Severity >= 2))).ToList();
            var black = ev.Count(e => e.Category == "GPU live dump" && (e.Id == 0x1B8 || e.Id == 0x1A8));
            if (gpu.Count > 0 || black > 0)
                f.Add(new Finding(3, "GPU", gpu.Count > 0 ? Dates.Count(gpu.Count, "GPU crash", "GPU crashes") : Dates.Count(black, "black screen"),
                    "GPU hangs (TDR 0x141), driver errors and black screens point at the graphics path: the driver, GPU clocks or undervolt, " +
                    "the 12V power cable, or unstable RAM." + (gpu.Count > 0 && black > 0 ? " " + Dates.Count(black, "black screen") + " too." : "") +
                    (gpu.Count > 0 ? " Last: " + gpu.Max(e => e.Time).ToString("yyyy-MM-dd") + "." : "")));

            int whea = ev.Count(e => e.Category == "Hardware");
            f.Add(whea > 0 ? new Finding(3, "Hardware", Dates.Count(whea, "hardware error"),
                                 "WHEA errors from the CPU, memory controller or PCIe bus. Usually an overclock or failing hardware. Details: Crashes & errors.")
                           : new Finding(0, "Hardware", "No hardware errors", ""));

            int disk = ev.Count(e => e.Category == "Disk");
            f.Add(disk > 0 ? new Finding(2, "Drives", Dates.Count(disk, "disk warning"), "Disk, NTFS or NVMe errors in Windows' logs. Details: Crashes & errors (type Disk).")
                           : new Finding(0, "Drives", "No disk errors", ""));

            foreach (var r in x.Drives ?? new List<DriveRow>())
            {
                if (r.Health != null && r.Health != "Healthy") f.Add(new Finding(3, "Drives", r.Letter + " " + r.Health.ToLowerInvariant(), r.Disk + ". Back up now."));
                double pct = r.SizeGB > 0 ? r.FreeGB / r.SizeGB * 100 : 100;
                if (pct < 10) f.Add(new Finding(2, "Drives", string.Format("{0} {1:0}% full", r.Letter, 100 - pct),
                    string.Format("{0:0} GB free. Full SSDs slow down, and Windows updates and restore points fail. Keep 10-15% free.", r.FreeGB)));
                if (r.WriteProblem) f.Add(new Finding(3, "Drives", r.Letter + " apps can't write", r.UserWrite +
                    ". Fix (admin PowerShell): icacls " + r.Letter + "\\ /grant \"*S-1-5-11:(OI)(CI)M\""));
                int t; if (int.TryParse((r.Temp ?? "").Split(' ')[0], out t) && t >= 65) f.Add(new Finding(2, "Drives", r.Letter + " hot (" + r.Temp + ")", r.Disk));
            }

            string bcd = (x.BootConfig ?? "").ToLowerInvariant();
            var tweaks = TimerTweaks.Where(k => bcd.Contains(k)).ToList();
            if (tweaks.Count > 0)
                f.Add(new Finding(2, "Windows", Dates.Count(tweaks.Count, "boot timer tweak"),
                    string.Join(", ", tweaks.ToArray()) + ": 'gaming tweaks' that force a platform timer (HAL event 17) and usually hurt more than help. " +
                    "Undo (admin): " + string.Join(" ; ", tweaks.Select(k => "bcdedit /deletevalue " + k).ToArray())));

            if (x.BiosDate != DateTime.MinValue && x.BiosDate < x.Now.AddMonths(-9))
                f.Add(new Finding(2, "Firmware", "Old BIOS (" + Dates.Long(x.BiosDate) + ")", "Newer BIOS versions often fix memory, PCIe and stability problems. Check your board's support page."));
            if (x.HasIgpu) f.Add(new Finding(1, "GPU", "Integrated graphics on",
                "If no monitor is plugged into the motherboard, turning it off in the BIOS (IGD / Integrated Graphics) removes a cause of black screens and frees about 2 GB of RAM."));

            if (x.LiveKernelReportBytes > (1L << 30))
                f.Add(new Finding(2, "Drives", string.Format("{0:0.0} GB of old GPU dumps", x.LiveKernelReportBytes / 1073741824.0),
                    @"C:\Windows\LiveKernelReports. Disk Cleanup (System error memory dump files) removes them once you no longer need them."));
            if (x.HiberfilBytes > (8L << 30))
                f.Add(new Finding(1, "Drives", string.Format("hiberfil.sys: {0:0.0} GB", x.HiberfilBytes / 1073741824.0), "If you never use Hibernate, 'powercfg /h off' (admin) frees it."));

            var hwDrivers = (x.RunningDrivers ?? new List<string>())
                .Where(n => n != null && HardwareAccessDrivers.Any(k => n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            if (hwDrivers.Count >= 3)
                f.Add(new Finding(2, "Software", hwDrivers.Count + " RGB and monitoring drivers",
                    string.Join(", ", hwDrivers.ToArray()) + ". Several tools reading the same sensors at once can cause hangs. Keep one monitoring and one RGB tool."));
            return f.OrderByDescending(r => r.Level).ToList();
        }
    }
}
