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
        /// <summary>How titles name the range: "in the last 30 days", "since Nov 20". Null: "in the last 180 days".</summary>
        public string RangePhrase;

        /// <summary>A copy that looks at another time range (the PC isn't read again).</summary>
        public FindingInputs WithRange(DateTime since, string phrase)
        {
            var copy = (FindingInputs)MemberwiseClone();
            copy.Since = since; copy.RangePhrase = phrase;
            return copy;
        }
    }

    /// <summary>The rules behind the Overview cards and "What we found". No I/O here: same inputs, same findings.</summary>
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
            string range = string.IsNullOrEmpty(x.RangePhrase) ? "in the last 180 days" : x.RangePhrase;
            var ev = (x.Events ?? new List<CrashEvent>()).Where(e => e.Time >= since).ToList();
            var dumps = (x.Dumps ?? new List<DumpInfo>()).Where(d => (d.CrashTime ?? d.FileTime) >= since).ToList();

            var bsods = ev.Where(e => e.Source == "Microsoft-Windows-WER-SystemErrorReporting" && e.Id == 1001).ToList();
            var gpuDumps = dumps.Where(d => d.FaultModule != null && d.FaultModule.StartsWith("nv", StringComparison.OrdinalIgnoreCase)).ToList();
            if (bsods.Count > 0)
                f.Add(new Finding(3, "Crashes", bsods.Count + " blue screen(s) " + range,
                    string.Join("; ", bsods.Select(b => b.Time.ToString("yyyy-MM-dd HH:mm") + " " + b.Summary).ToArray()) +
                    (gpuDumps.Count > 0 ? ". Crash dump points at the NVIDIA driver (" + gpuDumps[0].FaultLabel + ")." : "")));
            else f.Add(new Finding(0, "Crashes", "No blue screens " + range, ""));

            var hard = ev.Where(e => e.Source == "Microsoft-Windows-Kernel-Power" && !(e.Summary ?? "").StartsWith("Rebooted after")).ToList();
            if (hard.Count > 0)
                f.Add(new Finding(hard.Count > 1 ? 3 : 2, "Crashes", hard.Count + " hard reset / power-loss event(s) without a crash dump " + range,
                    "Usually a frozen PC that was power-cycled, a power cut, or the PSU tripping. Times: " + string.Join(", ", hard.Select(h => h.Time.ToString("yyyy-MM-dd HH:mm")).ToArray())));

            var gpu = ev.Where(e => (e.Category == "GPU" || (e.Category == "GPU live dump" && e.Severity >= 2))).ToList();
            var black = ev.Count(e => e.Category == "GPU live dump" && (e.Id == 0x1B8 || e.Id == 0x1A8));
            if (gpu.Count > 0 || black > 0)
                f.Add(new Finding(3, "GPU", gpu.Count + " GPU hang/driver error(s) and " + black + " black-screen capture(s) " + range,
                    "TDRs (0x141), NVIDIA driver errors and black screens point at the GPU path: driver, GPU clocks/undervolt, 12V power cable, or system RAM instability. Last: " +
                    (gpu.Count > 0 ? gpu.Max(e => e.Time).ToString("yyyy-MM-dd") : "-")));

            int whea = ev.Count(e => e.Category == "Hardware");
            f.Add(whea > 0 ? new Finding(3, "Hardware", whea + " WHEA hardware error(s) " + range, "CPU/memory-controller/PCIe errors. See Crashes & errors for details.")
                           : new Finding(0, "Hardware", "No WHEA hardware errors " + range, "No machine-check or PCIe errors were reported by the CPU."));

            int disk = ev.Count(e => e.Category == "Disk");
            f.Add(disk > 0 ? new Finding(2, "Drives", disk + " disk/storage warning(s) " + range, "See Crashes & errors (type Disk).")
                           : new Finding(0, "Drives", "No disk, NTFS or NVMe errors " + range, ""));

            foreach (var r in x.Drives ?? new List<DriveRow>())
            {
                if (r.Health != null && r.Health != "Healthy") f.Add(new Finding(3, "Drives", r.Letter + " reports health: " + r.Health, r.Disk));
                double pct = r.SizeGB > 0 ? r.FreeGB / r.SizeGB * 100 : 100;
                if (pct < 10) f.Add(new Finding(2, "Drives", string.Format("{0} is {1:0}% full ({2:0} GB free)", r.Letter, 100 - pct, r.FreeGB),
                    "SSDs slow down and Windows updates/restore points fail when nearly full. Keep at least 10-15% free."));
                if (r.WriteProblem) f.Add(new Finding(3, "Drives", r.Letter + "\\ is not writable by normal apps", r.UserWrite +
                    ". Fix (admin PowerShell): icacls " + r.Letter + "\\ /grant \"*S-1-5-11:(OI)(CI)M\""));
                int t; if (int.TryParse((r.Temp ?? "").Split(' ')[0], out t) && t >= 65) f.Add(new Finding(2, "Drives", r.Letter + " is running hot (" + r.Temp + ")", r.Disk));
            }

            string bcd = (x.BootConfig ?? "").ToLowerInvariant();
            var tweaks = TimerTweaks.Where(k => bcd.Contains(k)).ToList();
            if (tweaks.Count > 0)
                f.Add(new Finding(2, "Windows", "Boot timer tweaks set: " + string.Join(", ", tweaks.ToArray()),
                    "These 'gaming tweaks' force the clock interrupt onto a platform timer (that is the HAL event 17 warning) and usually hurt more than help. " +
                    "Revert (admin): " + string.Join(" ; ", tweaks.Select(k => "bcdedit /deletevalue " + k).ToArray())));

            if (x.BiosDate != DateTime.MinValue && x.BiosDate < x.Now.AddMonths(-9))
                f.Add(new Finding(2, "Firmware", "BIOS is from " + x.BiosDate.ToString("yyyy-MM-dd"), "Newer BIOS/AGESA releases often fix memory, PCIe and stability issues. Check the board's support page."));
            if (x.HasIgpu) f.Add(new Finding(1, "GPU", "CPU integrated graphics is enabled alongside the dedicated GPU",
                "If no monitor is plugged into the motherboard, disabling it in BIOS (IGD/Integrated Graphics) removes a variable for black screens and frees ~2 GB of reserved RAM."));

            if (x.LiveKernelReportBytes > (1L << 30))
                f.Add(new Finding(2, "Drives", string.Format("{0:0.0} GB of old GPU/kernel diagnostic dumps", x.LiveKernelReportBytes / 1073741824.0),
                    @"C:\Windows\LiveKernelReports can be cleaned up with Disk Cleanup (System error memory dump files) once you no longer need them."));
            if (x.HiberfilBytes > (8L << 30))
                f.Add(new Finding(1, "Drives", string.Format("hiberfil.sys uses {0:0.0} GB on C:", x.HiberfilBytes / 1073741824.0), "If you never use Hibernate: 'powercfg /h off' (admin) frees it."));

            var hwDrivers = (x.RunningDrivers ?? new List<string>())
                .Where(n => n != null && HardwareAccessDrivers.Any(k => n.IndexOf(k, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
            if (hwDrivers.Count >= 3)
                f.Add(new Finding(2, "Software", hwDrivers.Count + " low-level hardware-access drivers are loaded (RGB / monitoring / tuning tools)",
                    string.Join(", ", hwDrivers.ToArray()) + ". Several tools polling the same SMBus/sensors at once is a known source of hangs and instability; keep one monitoring + one RGB tool."));
            return f.OrderByDescending(r => r.Level).ToList();
        }
    }
}
