// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// One second of a GPU check, for the main graphics card (<see cref="HardwareSnapshot.MainGpu"/>), built from the same
    /// sensor update the GPU tab shows. Null means not read that second, or the card doesn't report it: AMD and Intel have
    /// no limit flags, RTX 50 cards have no hot spot. Units are fixed so checks from any PC compare: %, MHz, °C, W and MB
    /// (1 MB = 1,048,576 bytes).
    /// </summary>
    public sealed class GpuSample
    {
        /// <summary>Whole seconds since the check started. A missed update leaves a gap; it is never filled in.</summary>
        public int Time;
        /// <summary>GPU load, 0-100.</summary>
        public double? Load;
        public double? ClockMhz;
        /// <summary>
        /// The highest clock NVML allows, read once at the start. NVIDIA only. Information, not a target: it is far above
        /// what cards reach (3,105 MHz on a 4080 SUPER that boosts to about 2,800).
        /// </summary>
        public double? MaxClockMhz;
        public double? TempC, HotSpotC;
        public double? PowerW;
        /// <summary>The power limit in force, read once at the start. NVIDIA only.</summary>
        public double? PowerLimitW;
        public double? VramUsedMb, VramTotalMb;
        /// <summary>
        /// The live PCIe link. NVIDIA only: Windows keeps the link a card trained at start and never updates it (it said
        /// Gen4 while NVML said Gen2 on the test PC), so other cards leave these empty.
        /// </summary>
        public int? PcieGen, PcieLanes;
        /// <summary>The most the card can use in this slot (NVML), else what Windows says the card supports. Read once at the start.</summary>
        public int? PcieMaxGen, PcieMaxLanes;
        /// <summary>Load of the busiest CPU thread, 0-100.</summary>
        public double? CpuThread;
        /// <summary>NVML's clock limit reasons, as the bits in <see cref="GpuLimits"/>; null without an NVIDIA card.</summary>
        public ulong? Flags;
        /// <summary>
        /// The game's window was in front this second, so it counts as game time at any load: a capped game on a strong card
        /// can run under <see cref="GpuCheck.CountedLoad"/>. Null when it wasn't read (a check from 2.1.0, a test).
        /// </summary>
        public bool? GameInFront;

        /// <summary>The limit reason was set this second. False when there are no flags.</summary>
        public bool Has(ulong flag) { return Flags.HasValue && (Flags.Value & flag) != 0; }
    }

    /// <summary>NVML's clock limit reasons: the bits of <see cref="GpuSample.Flags"/>, the same as <see cref="Nvml.LimitReasons"/>.</summary>
    public static class GpuLimits
    {
        public const ulong Idle = 0x1, ClockSetting = 0x2, PowerLimit = 0x4, HardwareSlowdown = 0x8, SyncBoost = 0x10,
            Temperature = 0x20, Overheating = 0x40, PowerBrake = 0x80, DisplayClock = 0x100, BoardLimit = 0x200, Reliability = 0x400;
    }

    /// <summary>The header of a check file: which card, which PC setup, which game, and when.</summary>
    public sealed class GpuCheckInfo
    {
        /// <summary>The file format this version writes.</summary>
        public const int CurrentFormat = 1;

        /// <summary>The file's format. A newer one is read as far as this version understands it.</summary>
        public int Format = CurrentFormat;
        /// <summary>The version of Is It Cooked? that recorded it: "2.1.0".</summary>
        public string App = "";
        public DateTime Start, End;
        /// <summary>"NVIDIA GeForce RTX 4080 SUPER".</summary>
        public string Gpu = "";
        /// <summary>PCI vendor and device ID, written as [10DE:2702]. 0 when unknown.</summary>
        public int VendorId, DeviceId;
        /// <summary>The GPU driver as people know it: "591.44" for NVIDIA, Windows' number for the others.</summary>
        public string Driver = "";
        /// <summary>The motherboard's BIOS version: "F12".</summary>
        public string Bios = "";
        /// <summary>The program that used the GPU most: "cs2.exe". Empty when unknown.</summary>
        public string Game = "";
        /// <summary>The user's note: "Mirage, high settings". One line of plain text; shown, never run or opened.</summary>
        public string Note = "";
        /// <summary>Kept until deleted by hand: never removed to make room.</summary>
        public bool Pinned;
        /// <summary>
        /// Seconds of game time: the samples that count. Null until known. Worked out again whenever the samples are read;
        /// the header keeps it so the list of checks needn't read them (2.1.4 and older don't write it).
        /// </summary>
        public int? GameSeconds;

        // ---- not in the file ----
        /// <summary>The file it was read from; null before it's saved.</summary>
        public string Path;
        /// <summary>Opened with Open file…: someone else's check, shown but never changed or added to the list.</summary>
        public bool ReadOnly;

        public TimeSpan Duration { get { return End > Start ? End - Start : TimeSpan.Zero; } }

        /// <summary>The same graphics card model: the same PCI IDs, or the same name when an ID is missing.</summary>
        public bool SameGpu(GpuCheckInfo other)
        {
            if (other == null) return false;
            if (VendorId != 0 && DeviceId != 0 && other.VendorId != 0 && other.DeviceId != 0)
                return VendorId == other.VendorId && DeviceId == other.DeviceId;
            return string.Equals((Gpu ?? "").Trim(), (other.Gpu ?? "").Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Both checks know their game and it's the same one.</summary>
        public bool SameGame(GpuCheckInfo other)
        {
            if (other == null || string.IsNullOrWhiteSpace(Game) || string.IsNullOrWhiteSpace(other.Game)) return false;
            return string.Equals(Game.Trim(), other.Game.Trim(), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>A check as it is stored: the header and one sample per second.</summary>
    public sealed class GpuCheckFile
    {
        public GpuCheckInfo Info = new GpuCheckInfo();
        public List<GpuSample> Samples = new List<GpuSample>();
    }

    /// <summary>What held the card back. The order is the order of section 4 of the plan, not a level.</summary>
    public enum GpuVerdictKind { Overheating, Heat, PowerDelivery, SlowLink, VramFull, CpuLimited, FrameCap, FullSpeed }

    /// <summary>
    /// One verdict of a check. It is a <see cref="Finding"/> (area "GPU"), so the GPU tab shows it with the finding list and
    /// the latest check's warnings can join the Overview's findings as they are.
    /// </summary>
    public sealed class GpuVerdict : Finding
    {
        public GpuVerdictKind Kind;
        /// <summary>The share of the counted seconds it applies to, 0-1. Null for Full speed.</summary>
        public double? Share;
        /// <summary>Worked out from temperatures and clocks because the card gives no limit flags (AMD, Intel): the text says "probably".</summary>
        public bool Estimated;

        public GpuVerdict(GpuVerdictKind kind, int level, string title, string detail) : base(level, "GPU", title, detail) { Kind = kind; }
    }

    /// <summary>
    /// The numbers behind the stats line and the compare table. Averages, maxima and shares are over the counted seconds
    /// only; null means never read.
    /// </summary>
    public sealed class GpuCheckStats
    {
        /// <summary>Samples recorded, and the ones counted as game time.</summary>
        public int Seconds, CountedSeconds;

        // Averages.
        public double? Load, ClockMhz, TempC, HotSpotC, PowerW, CpuThread;
        /// <summary>Average of hot spot minus core, over the seconds that have both.</summary>
        public double? HotSpotGapC;

        /// <summary>
        /// The clock the card holds at its best: a high percentile of the counted seconds. The "of" in "2,610 of 2,640 MHz",
        /// because NVML's maximum (<see cref="MaxClockMhz"/>) is far above what cards reach.
        /// </summary>
        public double? PeakClockMhz;
        /// <summary>NVML's maximum clock. Information only.</summary>
        public double? MaxClockMhz;
        public double? MaxTempC, MaxHotSpotC;
        public double? PowerLimitW;
        /// <summary>The most video memory used, and the card's total.</summary>
        public double? VramUsedMb, VramTotalMb;
        /// <summary>The usual link under load, and the most card and slot allow. Null when not known (not NVIDIA).</summary>
        public int? PcieGen, PcieLanes, PcieMaxGen, PcieMaxLanes;

        // Shares of the counted seconds, 0-1, one per verdict. Null: this card can't tell (no flags, no reading).
        // SlowLinkShare is of the seconds at GpuCheck.SlowLinkLoad or more: below it cards slow the link on purpose.
        public double? OverheatingShare, HeatShare, PowerBrakeShare, PowerLimitShare, SlowLinkShare, VramFullShare, CpuLimitedShare, FrameCapShare;
    }

    /// <summary>What <see cref="GpuCheck.Analyze(GpuCheckInfo, IList{GpuSample})"/> works out. Recomputed each time a check is opened.</summary>
    public sealed class GpuCheckResult
    {
        public GpuCheckInfo Info = new GpuCheckInfo();
        public IList<GpuSample> Samples = new List<GpuSample>();
        /// <summary>One per sample, in the same order: true for a second of game time (<see cref="GpuCheck.IsCounted"/>).</summary>
        public bool[] Counted = new bool[0];
        public int CountedSeconds;
        /// <summary>Under <see cref="GpuCheck.MinCountedSeconds"/> of game time: not saved, and no verdicts.</summary>
        public bool TooShort;
        public GpuCheckStats Stats = new GpuCheckStats();
        /// <summary>Worst first. Never empty unless <see cref="TooShort"/>: a check with nothing wrong says Full speed.</summary>
        public List<GpuVerdict> Verdicts = new List<GpuVerdict>();

        /// <summary>The worst verdict, or null.</summary>
        public GpuVerdict Main { get { return Verdicts.FirstOrDefault(); } }

        /// <summary>Level 2 and up: the verdicts that join the Overview's findings while the check is inside the time range.</summary>
        public List<GpuVerdict> Warnings { get { return Verdicts.Where(v => v.Level >= 2).ToList(); } }
    }

    /// <summary>What the GPU tab shows while a check records. Made on the sensor thread, read on the UI thread.</summary>
    public sealed class GpuCheckProgress
    {
        public bool Running;
        public TimeSpan Elapsed;
        /// <summary>Seconds of game time so far.</summary>
        public int CountedSeconds;
        /// <summary>The latest GPU load and temperature.</summary>
        public double? Load, TempC;
    }

    /// <summary>A check on the crash timeline: its own kind of marker, not a <see cref="ChangeKind"/>, so it's never a "since" range.</summary>
    public sealed class GpuCheckMarker
    {
        public DateTime Time;
        /// <summary>The check's file, to open it on click.</summary>
        public string Path;
        /// <summary>The main verdict: "Heat-limited 34% of the time".</summary>
        public string Title = "";
        public int Level;

        public static GpuCheckMarker From(GpuCheckResult r)
        {
            if (r == null || r.Info == null) return null;
            var main = r.Main;
            return new GpuCheckMarker { Time = r.Info.Start, Path = r.Info.Path, Title = main != null ? main.Title : "", Level = main != null ? main.Level : 0 };
        }
    }

    /// <summary>How a number or a verdict moved from the older check to the newer one. Changed: a number that moved, neither better nor worse.</summary>
    public enum GpuChange { Same, Better, Worse, New, Gone, Changed }

    /// <summary>One row of the compare table: "Hot spot", "104 °C", "88 °C", Better.</summary>
    public sealed class GpuStatChange
    {
        public string Label = "";
        public string Older = "", Newer = "";
        public GpuChange Change;
    }

    /// <summary>A verdict that is new, gone, or got better or worse: "Heat-limited", 34% → 0%, Gone.</summary>
    public sealed class GpuVerdictChange
    {
        public GpuVerdictKind Kind;
        /// <summary>The verdict's short title in the newer check, else in the older one.</summary>
        public string Title = "";
        public GpuChange Change;
        public double? OlderShare, NewerShare;
    }

    /// <summary>Two checks side by side (<see cref="GpuCheckCompare.Compare"/>).</summary>
    public sealed class GpuCheckComparison
    {
        public GpuCheckResult Older, Newer;
        public List<GpuStatChange> Stats = new List<GpuStatChange>();
        public List<GpuVerdictChange> Verdicts = new List<GpuVerdictChange>();
        /// <summary>Driver, BIOS and Windows changes between the two: "NVIDIA driver 581.80 → 591.44 (Dec 10)". Facts, never a cause.</summary>
        public List<string> Between = new List<string>();
        /// <summary>"Different graphics card.", "Different games. Compare the same game and settings."</summary>
        public List<string> Notes = new List<string>();
    }
}
