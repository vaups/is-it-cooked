// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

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
        /// <summary>Who made the main GPU: "NVIDIA", "AMD", "Intel", or null (see <see cref="Vendors.Gpu"/>). Picks the driver link.</summary>
        public string GpuVendor;
        /// <summary>Who made the CPU: "AMD", "Intel", or null. Picks the chipset driver link.</summary>
        public string CpuVendor;
        /// <summary>The RAM runs at its stock speed (EXPO/XMP off): the steps don't say to turn EXPO/XMP off.</summary>
        public bool RamAtStock;
        /// <summary>The GPU quick checks' readings (screens, PCIe link, power); null skips those checks.</summary>
        public GpuQuickInputs Gpu;
        /// <summary>The hard resets with what the power watch saw last (see <see cref="PowerWatch.Cuts"/>); null or empty: nothing was watched.</summary>
        public List<PowerCut> PowerCuts;
        /// <summary>The power watch is running: no need to say "turn it on".</summary>
        public bool PowerWatchOn;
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
    /// means; <see cref="Advice"/> adds the numbered steps and the buttons. The app shows them on click, the saved report in full.
    /// </summary>
    public static class FindingRules
    {
        /// <summary>
        /// Low-level hardware-access drivers installed by RGB, monitoring and tuning tools, matched at the start of the
        /// driver's name: anywhere in it, "gdrv" would also match Windows' own EhStorTcgDrv.
        /// </summary>
        static readonly string[] HardwareAccessDrivers =
            { "gdrv", "GVCIDrv", "MSIO", "CTIIO", "CorsairLLAccess", "cpuz", "AMDRyzenMaster", "inpout", "WinRing0", "RTCore", "NTIOLib", "HwRwDrv", "AsIO", "GLCKIO", "EneIo" };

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
            var gpuDumps = dumps.Where(d => Vendors.GpuDriverMaker(d.FaultModule) != null).ToList();
            string gpuInDump = gpuDumps.Count > 0 ? Vendors.GpuDriverMaker(gpuDumps[0].FaultModule) : null;
            if (bsods.Count > 0)
            {
                var codes = StopCodes(bsods, dumps);
                var blamed = BlamedDrivers(ev);
                var repeat = RepeatedCrash(dumps);
                bool windowsFiles = (blamed.Count > 0 && WindowsFileDrivers.Contains(blamed[0].Key)) ||
                                    (repeat != null && WindowsFileDrivers.Contains(repeat[0].FaultModule));
                f.Add(Advice.BlueScreens(new Finding(3, "Crashes", Dates.Count(bsods.Count, "blue screen"),
                    BlueScreenDetail(bsods, codes, blamed, repeat, x.Now) +
                    (gpuInDump != null ? " Crash dump points at the " + gpuInDump + " driver (" + gpuDumps[0].FaultLabel + ")." : "")),
                    codes, gpuInDump, x.GpuVendor, x.CpuVendor, x.RamAtStock, windowsFiles));
            }
            else f.Add(new Finding(0, "Crashes", "No blue screens", ""));

            var hard = ev.Where(PowerWatch.IsHardReset).ToList();
            if (hard.Count > 0)
            {
                // Windows logs the reset when it starts again, so GPU errors just before that are the PC freezing on them.
                int afterGpu = hard.Count(h => ev.Any(e => (e.Category == "GPU" || e.Category == "GPU live dump") && e.Time <= h.Time && e.Time >= h.Time - GpuBeforeReset));
                // The newest one the power watch saw decides the steps: Windows itself knows nothing about a power cut.
                var watched = (x.PowerCuts ?? new List<PowerCut>()).Where(c => c.Time >= since && c.Last != null).OrderByDescending(c => c.Time).FirstOrDefault();
                bool frozen = hard.All(h => (h.Summary ?? "").StartsWith(PowerWatch.ButtonSummary));
                f.Add(Advice.HardResets(new Finding(hard.Count > 1 ? 3 : 2, "Crashes", Dates.Count(hard.Count, HardReset),
                    "Restarts without a crash dump: a frozen PC that was switched off, a power cut, or the power supply tripping. " +
                    "Times: " + string.Join(", ", hard.Select(h => h.Time.ToString("yyyy-MM-dd HH:mm")).ToArray()) + "." +
                    (afterGpu > 0 ? " " + afterGpu + " right after GPU errors." : "") +
                    (watched != null ? " Last readings " + watched.Last.Time.ToString("yyyy-MM-dd HH:mm") + ": " +
                                       (watched.What.Length > 0 ? watched.What.Substring(0, 1).ToLowerInvariant() + watched.What.Substring(1) + ", " : "") + watched.Before + "." : "")),
                    watched != null ? watched.Kind : frozen ? PowerCutKind.Froze : PowerCutKind.Unknown, watched != null || x.PowerWatchOn));
            }

            var gpu = ev.Where(e => (e.Category == "GPU" || (e.Category == "GPU live dump" && e.Severity >= 2))).ToList();
            var black = ev.Count(e => e.Category == "GPU live dump" && (e.Id == 0x1B8 || e.Id == 0x1A8));
            // 0x193: Windows caught a display driver fault and carried on. Not crashes: they are a note on the GPU crashes, or a
            // warning of their own once there are enough to be a pattern.
            var liveDumps = ev.Where(e => e.Category == "GPU live dump" && e.Id == 0x193).ToList();
            if (gpu.Count > 0 || black > 0)
            {
                var also = new List<string>();
                if (gpu.Count > 0 && black > 0) also.Add(Dates.Count(black, "black screen"));
                if (liveDumps.Count > 0) also.Add(Dates.Count(liveDumps.Count, "live dump"));
                f.Add(Advice.GpuCrashes(new Finding(3, "GPU", gpu.Count > 0 ? Dates.Count(gpu.Count, "GPU crash", "GPU crashes") : Dates.Count(black, "black screen"),
                    "GPU hangs (TDR 0x141), driver errors and black screens point at the graphics path: the driver, GPU clocks or undervolt, " +
                    "the 12V power cable, or unstable RAM." + (also.Count > 0 ? " " + string.Join(" and ", also.ToArray()) + " too." : "") +
                    (gpu.Count > 0 ? " Last: " + gpu.Max(e => e.Time).ToString("yyyy-MM-dd") + "." : "")), x.GpuVendor));
            }
            else if (liveDumps.Count >= ManyLiveDumps)
                f.Add(Advice.GpuLiveDumps(new Finding(2, "GPU", Dates.Count(liveDumps.Count, "GPU live dump"),
                    "Display driver faults Windows recovered from. Not crashes, but this many point at the GPU driver or the BIOS. " +
                    "Last: " + liveDumps.Max(e => e.Time).ToString("yyyy-MM-dd") + "."), x.GpuVendor));

            int whea = ev.Count(e => e.Category == "Hardware");
            f.Add(whea > 0 ? Advice.HardwareErrors(new Finding(3, "Hardware", Dates.Count(whea, "hardware error"),
                                 "WHEA errors from the CPU, memory controller or PCIe bus. Usually an overclock or failing hardware."), x.RamAtStock)
                           : new Finding(0, "Hardware", "No hardware errors", ""));

            var disk = ev.Where(e => e.Category == "Disk").ToList();
            var letters = CheckDrives(disk);
            f.Add(disk.Count > 0 ? Advice.DiskWarnings(new Finding(2, "Drives", Dates.Count(disk.Count, "disk warning"),
                                       (letters.Count > 0 ? string.Join(", ", letters.ToArray()) + (letters.Count == 1 ? " needs" : " need") + " a disk check. " : "") +
                                       "Disk, NTFS or NVMe errors in Windows' logs."), letters)
                                 : new Finding(0, "Drives", "No disk errors", ""));

            foreach (var r in x.Drives ?? new List<DriveRow>())
            {
                if (r.Health != null && r.Health != "Healthy") f.Add(Advice.DriveHealth(new Finding(3, "Drives", r.Letter + " " + r.Health.ToLowerInvariant(), r.Disk), r));
                double pct = r.SizeGB > 0 ? r.FreeGB / r.SizeGB * 100 : 100;
                if (pct < 10) f.Add(Advice.DriveFull(new Finding(2, "Drives", string.Format("{0} {1:0}% full", r.Letter, 100 - pct),
                    string.Format("{0:0} GB free. Full SSDs slow down, and Windows updates and restore points fail. Keep 10-15% free.", r.FreeGB))));
                if (r.WriteProblem) f.Add(Advice.CantWrite(new Finding(3, "Drives", r.Letter + " apps can't write", r.UserWrite), r));
                int t; if (int.TryParse((r.Temp ?? "").Split(' ')[0], out t) && t >= 65) f.Add(Advice.HotDrive(new Finding(2, "Drives", r.Letter + " hot (" + r.Temp + ")", r.Disk), r));
            }

            string bcd = (x.BootConfig ?? "").ToLowerInvariant();
            var tweaks = TimerTweaks.Where(k => bcd.Contains(k)).ToList();
            if (tweaks.Count > 0)
                f.Add(Advice.BootTweaks(new Finding(2, "Windows", Dates.Count(tweaks.Count, "boot timer tweak"),
                    string.Join(", ", tweaks.ToArray()) + ": 'gaming tweaks' that force a platform timer (HAL event 17) and usually hurt more than help."), tweaks));

            // The games' own crashes (only a warning: a game can crash on a healthy PC). GPU and hardware errors near them
            // are looked for in all the events, so one just before the range still counts.
            foreach (var game in Games.All)
            {
                var crashes = GameCrashes.Find(x.Events, game, since);
                if (crashes.Count > 0) f.Add(GameCrashes.Overview(game, crashes, x.Events, x.GpuVendor, x.Now));
            }

            if (x.BiosDate != DateTime.MinValue && x.BiosDate < x.Now.AddMonths(-9))
                f.Add(Advice.OldBios(new Finding(2, "Firmware", "Old BIOS (" + Dates.Long(x.BiosDate) + ")", "Newer versions often fix memory, PCIe and stability problems.")));
            // Screen, PCIe slot, battery and power limit. Not about the time range: they read the PC as it is now.
            f.AddRange(GpuQuickChecks.Evaluate(x.Gpu));
            // Turning the built-in graphics off would black out a screen that is plugged into the motherboard.
            if (x.HasIgpu && GpuQuickChecks.ScreensOnMotherboard(x.Gpu) == 0) f.Add(Advice.IntegratedGraphics(new Finding(1, "GPU", "Integrated graphics on",
                "If no monitor is plugged into the motherboard, turning it off removes a cause of black screens and frees about 2 GB of RAM.")));

            if (x.LiveKernelReportBytes > (1L << 30))
                f.Add(Advice.OldGpuDumps(new Finding(2, "Drives", string.Format("{0:0.0} GB of old GPU dumps", x.LiveKernelReportBytes / 1073741824.0),
                    @"In C:\Windows\LiveKernelReports. Safe to delete once the GPU problems are solved.")));
            if (x.HiberfilBytes > (8L << 30))
                f.Add(Advice.Hiberfil(new Finding(1, "Drives", string.Format("hiberfil.sys: {0:0.0} GB", x.HiberfilBytes / 1073741824.0),
                    "Only Hibernate and Fast Startup use it.")));

            var hwDrivers = (x.RunningDrivers ?? new List<string>())
                .Where(n => n != null && HardwareAccessDrivers.Any(k => n.StartsWith(k, StringComparison.OrdinalIgnoreCase))).ToList();
            if (hwDrivers.Count >= 3)
                f.Add(Advice.ToolDrivers(new Finding(2, "Software", hwDrivers.Count + " RGB and monitoring drivers",
                    string.Join(", ", hwDrivers.ToArray()) + ". Several tools reading the same sensors at once can cause hangs.")));
            return f.OrderByDescending(r => r.Level).ToList();
        }

        /// <summary>
        /// The stop codes of these blue screens, repeats included: from Windows' log ("Blue screen 0x7E ..."), or from the
        /// crash dumps when the log doesn't name them.
        /// </summary>
        static List<uint> StopCodes(List<CrashEvent> bsods, List<DumpInfo> dumps)
        {
            var codes = new List<uint>();
            foreach (var b in bsods)
            {
                var m = Regex.Match(b.Summary ?? "", @"0x([0-9A-Fa-f]{1,8})\b");
                uint code;
                if (m.Success && uint.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code) && code != 0) codes.Add(code);
            }
            if (codes.Count == 0) codes.AddRange(dumps.Where(d => d.BugCheck != 0).Select(d => d.BugCheck));
            return codes;
        }

        /// <summary>Windows' own file-system and transaction drivers: when Windows blames them, its files or a drive are damaged, or something corrupts memory.</summary>
        static readonly HashSet<string> WindowsFileDrivers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tm.sys", "clfs.sys", "fltmgr.sys", "ntfs.sys" };

        /// <summary>A crash dump with the same stop code at the same place this many times is one bug, not chance.</summary>
        const int SameCrashRepeats = 3;

        /// <summary>What the finding counts ("2 hard resets"): the Power tab finds it by this.</summary>
        public const string HardReset = "hard reset";

        /// <summary>One or two 0x193 live dumps in a range are normal on a healthy PC; from this many on they get a warning.</summary>
        const int ManyLiveDumps = 3;

        /// <summary>A hard reset this soon after GPU errors: the PC froze on them.</summary>
        static readonly TimeSpan GpuBeforeReset = TimeSpan.FromMinutes(10);

        /// <summary>
        /// The drivers Windows names in "Possibly related driver: tm.sys." after blue screens, the most named first, with how
        /// often. Names keep the case Windows first used.
        /// </summary>
        static List<KeyValuePair<string, int>> BlamedDrivers(IEnumerable<CrashEvent> events)
        {
            return events.Where(e => e.Category == "BSOD")
                .Select(e => Regex.Match(e.Summary ?? "", @"[Pp]ossibly related driver:\s*(\S+)"))
                .Where(m => m.Success).Select(m => m.Groups[1].Value.TrimEnd('.', ','))
                .Where(n => n.Length > 0)
                .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(g => new KeyValuePair<string, int>(g.First(), g.Count()))
                .OrderByDescending(kv => kv.Value).ToList();
        }

        /// <summary>The biggest group of crash dumps with the same stop code at the same place (driver + offset), if it repeats; otherwise null.</summary>
        static List<DumpInfo> RepeatedCrash(IEnumerable<DumpInfo> dumps)
        {
            return dumps.Where(d => d.BugCheck != 0 && d.FaultModule != null && d.FaultLabel != null)
                .GroupBy(d => d.Code + " " + d.FaultLabel.ToLowerInvariant())
                .Where(g => g.Count() >= SameCrashRepeats)
                .OrderByDescending(g => g.Count()).Select(g => g.ToList()).FirstOrDefault();
        }

        /// <summary>
        /// "Stop codes: 0x1A ×7, 0xC2 ×6, 0x3B. Last: Dec 6." then what the crashes point at: many different codes (unstable
        /// hardware), one crash over and over (software), and the drivers Windows names.
        /// </summary>
        static string BlueScreenDetail(List<CrashEvent> bsods, List<uint> codes, List<KeyValuePair<string, int>> blamed, List<DumpInfo> repeat, DateTime now)
        {
            var parts = new List<string>();
            var groups = codes.Select(Advice.Plain).GroupBy(c => c).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).ToList();
            if (groups.Count > 0)
            {
                bool names = groups.Count <= 2;   // a long list stays short: the two commonest are linked below anyway
                parts.Add((groups.Count == 1 ? "Stop code: " : "Stop codes: ") + string.Join(", ", groups.Select(g =>
                    LinkTable.Hex(g.Key) + (names ? " " + BugChecks.Name(g.Key) : "") + (g.Count() > 1 ? " ×" + g.Count() : "")).ToArray()) + ".");
            }
            parts.Add("Last: " + Dates.Short(bsods.Max(b => b.Time), now) + ".");
            if (Advice.JumpsAround(codes))
                parts.Add(groups.Count + " different stop codes: points at RAM, the CPU or a driver corrupting memory.");
            if (repeat != null)
                parts.Add("Same crash " + repeat.Count + " times (" + LinkTable.Hex(repeat[0].Code) + " at " + repeat[0].FaultLabel + "): points at a driver or Windows file, not random RAM errors.");
            if (blamed.Count > 0)
            {
                var top = blamed.Take(3).ToList();
                parts.Add((top.All(b => WindowsFileDrivers.Contains(b.Key)) ? "Windows blames its own file-system drivers: " : "Windows blames: ") +
                          string.Join(", ", top.Select(b => b.Key + (b.Value > 1 ? " ×" + b.Value : "")).ToArray()) + ".");
            }
            return string.Join(" ", parts.ToArray());
        }

        /// <summary>The drives Windows asked to check ("Volume E: ... requires an Online Scan"), as "E:", in order.</summary>
        static List<string> CheckDrives(IEnumerable<CrashEvent> diskEvents)
        {
            return diskEvents.SelectMany(e => Regex.Matches(e.Summary ?? "", @"\b[Vv]olume ([A-Za-z]):").Cast<Match>())
                .Select(m => m.Groups[1].Value.ToUpperInvariant() + ":").Distinct().OrderBy(l => l).ToList();
        }
    }
}
