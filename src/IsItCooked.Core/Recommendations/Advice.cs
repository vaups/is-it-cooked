// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// What to do about each finding: numbered steps and the buttons under them. <see cref="FindingRules"/> decides what is
    /// wrong; this decides what to suggest. Buttons open an official page from <see cref="LinkTable"/>, copy a command the
    /// user runs themselves, or open a page of the app. Nothing here changes the PC or goes online.
    /// </summary>
    public static class Advice
    {
        const string AdminShell = "Open PowerShell as administrator.";
        const string CopyCommand = "Copy command";

        static FindingAction MemoryTest() { return FindingAction.Page("Memory test", "tests/memory"); }
        static FindingAction CpuTest() { return FindingAction.Page("CPU test", "tests/cpu"); }
        static FindingAction DriveDetails() { return FindingAction.Page("Drive details", "hardware/storage"); }
        static FindingAction ShowErrors() { return FindingAction.Page("Show errors", PageIds.Crashes); }
        static FindingAction BiosAndDrivers() { return FindingAction.Page("BIOS & drivers", PageIds.Drivers); }
        static FindingAction Link(LinkEntry link) { return link == null ? null : FindingAction.Link(link); }

        /// <summary>Adds the steps and buttons (leaving out missing ones: a link the table has no entry for) and returns the finding.</summary>
        static Finding With(Finding f, IEnumerable<string> steps, params FindingAction[] actions)
        {
            f.Steps.AddRange(steps.Where(s => !string.IsNullOrEmpty(s)));
            foreach (var a in actions)
                if (a != null && !f.Actions.Any(b => b.Kind == a.Kind && b.Target == a.Target)) f.Actions.Add(a);
            return f;
        }

        /// <summary>This many different stop codes or more: the crashes jump around, as they do when RAM or the CPU is unstable.</summary>
        public const int ManyStopCodes = 4;

        /// <summary>Repairs Windows' own files, in one line PowerShell runs.</summary>
        public const string RepairWindowsCommand = "DISM /Online /Cleanup-Image /RestoreHealth; sfc /scannow";

        /// <summary>The overclock step, without EXPO/XMP when the RAM runs at stock speed already.</summary>
        static string UndoOverclock(bool ramAtStock)
        {
            return ramAtStock ? "Undo any overclock or undervolt, PBO included." : "Undo any overclock or undervolt, PBO and EXPO/XMP included.";
        }

        /// <summary>
        /// Blue screens. <paramref name="codes"/> are the stop codes in the range (repeats count); the commonest decides the
        /// steps, unless a crash dump blames a GPU driver (<paramref name="gpuDriverInDump"/>, the maker) or there are
        /// <see cref="ManyStopCodes"/> different ones (then RAM first). <paramref name="ramAtStock"/>: EXPO/XMP is off already.
        /// <paramref name="repairWindows"/>: Windows' own files are to blame, so the steps end with DISM and sfc.
        /// </summary>
        public static Finding BlueScreens(Finding f, IEnumerable<uint> codes, string gpuDriverInDump, string gpuVendor, string cpuVendor,
                                          bool ramAtStock = false, bool repairWindows = false)
        {
            var ranked = (codes ?? new uint[0]).Select(Plain).GroupBy(c => c).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
            var cause = gpuDriverInDump != null ? CrashCause.Gpu
                      : JumpsAround(ranked) ? CrashCause.Memory
                      : ranked.Count > 0 ? BugChecks.Cause(ranked[0]) : CrashCause.Driver;
            var docs = (ranked.Count == 0 ? new[] { LinkTable.StopCodes } : ranked.Take(2).Select(LinkTable.StopCode)).Select(Link).ToArray();
            var gpuDriver = Link(LinkTable.GpuDriver(gpuDriverInDump ?? gpuVendor));
            switch (cause)
            {
                case CrashCause.Gpu:
                    With(f, new[] { "Remove the GPU driver with DDU, then install the latest.", "Undo any GPU overclock or undervolt.", "Run the memory test." }, docs);
                    With(f, new string[0], gpuDriver, Link(LinkTable.Ddu), MemoryTest());
                    break;
                case CrashCause.Memory:
                    With(f, ramAtStock ? new[] { "Run the memory test.", "Test overnight with MemTest86+.", "If it finds errors, test one stick at a time." }
                                       : new[] { "Turn off EXPO/XMP and any memory overclock.", "Run the memory test.", "Test overnight with MemTest86+." }, docs);
                    With(f, new string[0], MemoryTest(), Link(LinkTable.MemTest86Plus));
                    break;
                case CrashCause.Storage:
                    With(f, new[] { "Back up important files.", "Check the drives' health.", "Update the SSD's firmware with its maker's tool." }, docs);
                    With(f, new string[0], DriveDetails());
                    break;
                case CrashCause.Hardware:
                    With(f, new[] { UndoOverclock(ramAtStock), "Update the BIOS.", "Run the CPU and memory tests." }, docs);
                    With(f, new string[0], BiosAndDrivers(), CpuTest(), MemoryTest());
                    break;
                default:
                    With(f, new[] { "Update Windows, then the chipset and GPU drivers.", "Undo any overclock or undervolt.", "Run the memory test." }, docs);
                    With(f, new string[0], Link(LinkTable.ChipsetDriver(cpuVendor)), gpuDriver, MemoryTest());
                    break;
            }
            if (repairWindows)
                With(f, new[] { AdminShell, "Run: " + RepairWindowsCommand }, FindingAction.Copy(CopyCommand, RepairWindowsCommand));
            return Cap(f, docs.Skip(1));
        }

        /// <summary>Buttons a card can show before it gets hard to scan.</summary>
        const int MaxButtons = 4;

        /// <summary>
        /// Keeps <see cref="MaxButtons"/> buttons: the <paramref name="extras"/> go first (a second stop-code page), then the
        /// last buttons, but never a Copy button (its command is a step).
        /// </summary>
        static Finding Cap(Finding f, IEnumerable<FindingAction> extras)
        {
            foreach (var a in extras.Where(a => a != null).Reverse().ToList())
                if (f.Actions.Count > MaxButtons) f.Actions.Remove(a);
            for (int i = f.Actions.Count - 1; i >= 0 && f.Actions.Count > MaxButtons; i--)
                if (f.Actions[i].Kind != ActionKind.CopyText) f.Actions.RemoveAt(i);
            return f;
        }

        /// <summary>0x1000007E is 0x7E with a flag bit; 0xC000021A keeps all its digits.</summary>
        internal static uint Plain(uint code) { return (code & 0xF0000000) == 0x10000000 ? code & 0x0FFFFFFF : code; }

        /// <summary>
        /// <see cref="ManyStopCodes"/> different stop codes or more, of more than one kind: crashes that jump around like that
        /// point at unstable RAM or CPU, or a driver corrupting memory, more than at any one code's usual suspect.
        /// </summary>
        public static bool JumpsAround(IEnumerable<uint> codes)
        {
            var distinct = (codes ?? new uint[0]).Select(Plain).Distinct().ToList();
            return distinct.Count >= ManyStopCodes && distinct.Select(BugChecks.Cause).Distinct().Count() > 1;
        }

        const string TryAnotherPsu = "Try another power supply.";

        /// <summary>
        /// Hard resets. <paramref name="kind"/> is what the power watch saw before the newest one it caught, and picks the
        /// steps. Unknown: nothing was seen, so the first step turns the watch on, unless it runs already
        /// (<paramref name="watching"/>).
        /// </summary>
        public static Finding HardResets(Finding f, PowerCutKind kind = PowerCutKind.Unknown, bool watching = false)
        {
            var power = FindingAction.Page("Power", PageIds.Hardware + "/power");
            switch (kind)
            {
                case PowerCutKind.UnderLoad:
                case PowerCutKind.RailDropped:
                    return With(f, new[] { "Push the GPU and CPU power plugs fully in, at both ends.",
                        "Set the GPU power limit to 70%. No more resets points at the power supply or a cable.", TryAnotherPsu }, power);
                case PowerCutKind.Overheated:
                    return With(f, new[] { "Check that the cooler's pump and fans run.", "Clean the dust out.", "Renew the thermal paste." },
                        FindingAction.Page("Fans", PageIds.Hardware + "/fans"));
                case PowerCutKind.Idle:
                    return With(f, new[] { "Plug the PC straight into the wall: no power strip.", "Update the BIOS.", TryAnotherPsu }, power, BiosAndDrivers());
                case PowerCutKind.Froze:
                    return With(f, new[] { "Undo any overclock or undervolt.", "Run the CPU and memory tests.", "Update the BIOS and chipset driver." },
                        CpuTest(), MemoryTest(), BiosAndDrivers());
            }
            return With(f, new[] { watching ? null : "Turn on Power watch and keep the app open: the next reset leaves its last readings.",
                    "Check the power cables at the wall, the power supply and the GPU.", "Undo any overclock or undervolt.", "Run the CPU and memory tests." },
                watching ? null : FindingAction.Page("Power watch", PageIds.Hardware + "/power"), CpuTest(), MemoryTest());
        }

        public static Finding GpuCrashes(Finding f, string gpuVendor)
        {
            return With(f, new[] { "Remove the GPU driver with DDU, then install the latest.", "Undo any GPU overclock or undervolt.", "Push the GPU power cables fully in.", "Run the memory test." },
                Link(LinkTable.GpuDriver(gpuVendor)), Link(LinkTable.Ddu), MemoryTest());
        }

        /// <summary>Many 0x193 live dumps and no GPU crash: the driver and the firmware, nothing about cables or RAM.</summary>
        public static Finding GpuLiveDumps(Finding f, string gpuVendor)
        {
            return With(f, new[] { "Remove the GPU driver with DDU, then install the latest.", "Update the BIOS and chipset driver." },
                Link(LinkTable.GpuDriver(gpuVendor)), Link(LinkTable.Ddu), BiosAndDrivers());
        }

        public static Finding HardwareErrors(Finding f, bool ramAtStock = false)
        {
            return With(f, new[] { UndoOverclock(ramAtStock), "Update the BIOS and chipset driver.", "Run the CPU and memory tests." },
                ShowErrors(), BiosAndDrivers(), CpuTest(), MemoryTest());
        }

        /// <summary>Checks and repairs the file system of these drives ("E:"), in one line PowerShell runs.</summary>
        public static string CheckDiskCommand(IEnumerable<string> letters) { return string.Join("; ", letters.Select(l => "chkdsk " + l + " /f").ToArray()); }

        /// <summary>Disk warnings. <paramref name="letters"/>: the drives Windows asked to check ("E:"), which get chkdsk.</summary>
        public static Finding DiskWarnings(Finding f, IList<string> letters = null)
        {
            if (letters != null && letters.Count > 0)
            {
                string command = CheckDiskCommand(letters);
                return With(f, new[] { "Back up important files.", AdminShell, "Run: " + command, "Answer Y if it asks." },
                    FindingAction.Copy(CopyCommand, command), ShowErrors(), DriveDetails());
            }
            return With(f, new[] { "Back up important files.", "Check the drives' health.", "Reseat the drive's cable, or the SSD in its slot." },
                ShowErrors(), DriveDetails());
        }

        /// <summary>The drive reports a warning or worse.</summary>
        public static Finding DriveHealth(Finding f, DriveRow r)
        {
            var tool = LinkTable.DriveTool(r.Disk);
            return With(f, new[] { "Back up this drive now.", tool != null ? "Check it with " + tool.Label + "." : "Check its details.", "Replace it if the warning stays." },
                Link(tool), DriveDetails());
        }

        public static Finding DriveFull(Finding f)
        {
            return With(f, new[] { "Empty the Recycle Bin.", "Uninstall games and apps you don't use.", "Move big files to another drive." },
                Link(LinkTable.FreeUpSpace));
        }

        /// <summary>The command that lets signed-in users change files on the drive again.</summary>
        public static string WriteAccessCommand(string letter) { return "icacls " + letter + "\\ /grant \"*S-1-5-11:(OI)(CI)M\""; }

        public static Finding CantWrite(Finding f, DriveRow r)
        {
            string command = WriteAccessCommand(r.Letter);
            return With(f, new[] { AdminShell, "Run: " + command }, FindingAction.Copy(CopyCommand, command));
        }

        public static Finding HotDrive(Finding f, DriveRow r)
        {
            var tool = LinkTable.DriveTool(r.Disk);
            bool nvme = (r.Kind ?? "").IndexOf("NVMe", System.StringComparison.OrdinalIgnoreCase) >= 0;
            return With(f, new[] { "Improve airflow over the drive.", nvme ? "Fit a heatsink to the SSD." : null, tool != null ? "Update its firmware with " + tool.Label + "." : null },
                Link(tool), DriveDetails());
        }

        /// <summary>Undoes the boot timer tweaks, in one line PowerShell runs.</summary>
        public static string UndoTweaksCommand(IEnumerable<string> tweaks) { return string.Join("; ", tweaks.Select(k => "bcdedit /deletevalue " + k).ToArray()); }

        public static Finding BootTweaks(Finding f, IEnumerable<string> tweaks)
        {
            string command = UndoTweaksCommand(tweaks);
            return With(f, new[] { AdminShell, "Run: " + command, "Restart the PC." }, FindingAction.Copy(CopyCommand, command));
        }

        public static Finding OldBios(Finding f)
        {
            return With(f, new[] { "Find the newest BIOS for your board.", "Read its notes and follow the maker's update guide.", "Keep the PC on until it finishes." },
                BiosAndDrivers());
        }

        public static Finding IntegratedGraphics(Finding f)
        {
            return With(f, new[] { "Check that no monitor uses the motherboard's video ports.", "In the BIOS, turn off Integrated Graphics (IGD)." },
                BiosAndDrivers());
        }

        public static Finding OldGpuDumps(Finding f)
        {
            return With(f, new[] { "Open Disk Cleanup and choose Clean up system files.", "Tick System error memory dump files." },
                Link(LinkTable.FreeUpSpace));
        }

        public const string HibernateOffCommand = "powercfg /h off";

        public static Finding Hiberfil(Finding f)
        {
            return With(f, new[] { AdminShell, "Run: " + HibernateOffCommand }, FindingAction.Copy(CopyCommand, HibernateOffCommand));
        }

        public static Finding ToolDrivers(Finding f)
        {
            return With(f, new[] { "Keep one monitoring tool and one RGB tool.", "Uninstall the others, then restart." },
                Link(LinkTable.UninstallApps));
        }

        /// <summary>Steam checks the game's files and replaces broken ones. Opens Steam, only on a click.</summary>
        public static FindingAction VerifyGameFiles(int steamAppId) { return new FindingAction("Verify game files", ActionKind.OpenUrl, LinkTable.SteamValidate(steamAppId)); }

        /// <summary>
        /// A game's crashes with one likely cause (see <see cref="GameCrashes.Diagnose"/>). The GPU driver link is for the
        /// maker whose driver it crashed in, otherwise the PC's GPU.
        /// </summary>
        public static Finding GameCrash(Finding f, CrashDiagnosis d, int steamAppId, string gpuVendor)
        {
            var gpuDriver = Link(LinkTable.GpuDriver(d.GpuMaker ?? gpuVendor));
            switch (d.Cause)
            {
                case GameCrashCause.GpuDriver:
                    return With(f, new[] { "Update the GPU driver.", "If it keeps crashing, remove it with DDU, then install it again.",
                                           "Undo any GPU overclock or undervolt.", "Run the memory test." },
                        gpuDriver, Link(LinkTable.Ddu), MemoryTest());
                case GameCrashCause.UnstableRam:
                    return With(f, new[] { "Turn off EXPO/XMP and any overclock or undervolt.", "Run the memory test.", "Test overnight with MemTest86+." },
                        MemoryTest(), Link(LinkTable.MemTest86Plus));
                case GameCrashCause.OutOfMemory:
                    return With(f, new[] { "Close other apps while you play.", "Set the page file to System managed.", "Run the memory test." },
                        MemoryTest());
                case GameCrashCause.Overlay:
                    var o = d.Overlay;
                    return With(f, new[] { "Turn off the " + (o != null ? o.Name : "overlay") + ".", "Update " + (o != null ? o.App : "its app") + " if you want to keep it." });
                case GameCrashCause.PcCrashes:
                    return With(f, new[] { "Fix the PC's blue screens and resets first.", "Then verify the game files in Steam." },
                        ShowErrors(), VerifyGameFiles(steamAppId));
                default:
                    return With(f, new[] { "Verify the game files in Steam.", "Update the GPU driver.", "Turn off overlays: Steam, Discord, RivaTuner." },
                        VerifyGameFiles(steamAppId), gpuDriver);
            }
        }
    }
}
