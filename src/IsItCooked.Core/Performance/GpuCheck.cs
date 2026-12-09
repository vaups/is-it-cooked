// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// Works out a GPU check's result from its samples alone: which seconds count as game time, the stats and the verdicts
    /// (section 4 of the plan). No I/O, so old checks get the newest rules each time they're opened.
    /// All text uses the invariant culture: results read the same under any Windows language setting.
    /// </summary>
    public static class GpuCheck
    {
        /// <summary>
        /// A second counts as game time from this GPU load, so the desktop doesn't skew the result; also under it while the
        /// game's window is in front (<see cref="GpuSample.GameInFront"/>). To be tuned.
        /// </summary>
        public const double CountedLoad = 30;
        /// <summary>Under this much game time a check isn't saved: "Too short. Play for 5+ min."</summary>
        public const int MinCountedSeconds = 180;
        /// <summary>A check stops by itself after this long.</summary>
        public const int MaxSeconds = 3600;

        // ---- The limits of section 4. Starting points: real recordings (section 9) tune them, and the tests lock them in. ----

        /// <summary>The "of" clock in the stats line: this percentile of the counted seconds, so one spike doesn't set it.</summary>
        public const double PeakClockPercentile = 0.95;

        /// <summary>Overheating: NVIDIA's emergency heat flag in this many counted seconds, that is, at all.</summary>
        public const int OverheatingMinSeconds = 1;
        /// <summary>Heat-limited from this share of the counted seconds.</summary>
        public const double HeatMinShare = 0.10;
        /// <summary>Without limit flags (AMD, Intel), a hot second only counts while the clock is this far below the check's peak.</summary>
        public const double HeatClockDrop = 0.05;
        /// <summary>AMD cards slow down when the hot spot reaches this.</summary>
        public const double AmdHotSpotLimitC = 110;
        /// <summary>Intel cards, and NVIDIA cards without flags (an old recording): the hot spot at its limit.</summary>
        public const double HotSpotLimitC = 105;
        /// <summary>AMD and Intel: the core at its limit. AMD uses it only when there's no hot spot reading.</summary>
        public const double CoreLimitC = 95;
        /// <summary>NVIDIA without flags: the core at the card's usual maximum.</summary>
        public const double NvidiaCoreLimitC = 87;
        /// <summary>A hot spot this far above the core, on average, points to old thermal paste.</summary>
        public const double PasteGapC = 25;

        /// <summary>Power brake (or hardware slowdown without overheating) from this share.</summary>
        public const double PowerBrakeMinShare = 0.01;

        /// <summary>The PCIe link is judged from this GPU load only: below it cards slow the link on purpose to save power.</summary>
        public const double SlowLinkLoad = 50;
        /// <summary>Slow link from this share of those seconds.</summary>
        public const double SlowLinkMinShare = 0.5;

        /// <summary>Video memory counts as full from this share of the total.</summary>
        public const double VramFullRatio = 0.95;
        public const double VramFullMinShare = 0.10;

        /// <summary>CPU-limited: the busiest CPU thread at this load or more while the GPU is under <see cref="CpuLimitedGpuLoad"/>.</summary>
        public const double CpuBusyThread = 95;
        public const double CpuLimitedGpuLoad = 75;
        public const double CpuLimitedMinShare = 0.30;

        /// <summary>Frame cap: the GPU under this load and the busiest CPU thread under <see cref="FrameCapCpuThread"/>.</summary>
        public const double FrameCapGpuLoad = 75;
        public const double FrameCapCpuThread = 80;
        public const double FrameCapMinShare = 0.60;

        /// <summary>
        /// Limit flags that mean the card was held back: a second with one is never a frame cap. The power limit is among
        /// them for that, but on its own it is never a verdict: sitting at the limit under full load is normal.
        /// </summary>
        const ulong HeldBack = GpuLimits.Temperature | GpuLimits.Overheating | GpuLimits.PowerBrake | GpuLimits.HardwareSlowdown | GpuLimits.PowerLimit;

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// The second is game time: the GPU at <see cref="CountedLoad"/> or more, or the game in front and the card not idle
        /// (a frame cap can keep a strong card far under 30%). The one rule the recorder, the analysis and the charts share.
        /// </summary>
        public static bool IsCounted(GpuSample s)
        {
            if (s == null || !s.Load.HasValue) return false;
            return s.Load.Value >= CountedLoad || (s.GameInFront == true && !s.Has(GpuLimits.Idle));
        }

        public static GpuCheckResult Analyze(GpuCheckFile check)
        {
            return Analyze(check != null ? check.Info : null, check != null ? (IList<GpuSample>)check.Samples : null);
        }

        /// <summary>The counted seconds, stats and verdicts, worst first.</summary>
        public static GpuCheckResult Analyze(GpuCheckInfo info, IList<GpuSample> samples)
        {
            var list = (samples ?? new List<GpuSample>()).Where(s => s != null).ToList();
            var r = new GpuCheckResult { Info = info ?? new GpuCheckInfo(), Samples = list };
            r.Counted = list.Select(IsCounted).ToArray();
            var game = list.Where(IsCounted).ToList();
            r.CountedSeconds = game.Count;
            r.TooShort = game.Count < MinCountedSeconds;
            var t = Work(list, game, VendorOf(r.Info));
            r.Stats = t.Stats;
            if (!r.TooShort) r.Verdicts = Verdicts(t);
            return r;
        }

        /// <summary>
        /// The latest check's warnings (level 2+) that join the Overview's findings: only while the check started inside the
        /// time range. Tips and Full speed stay on the GPU tab.
        /// </summary>
        public static List<GpuVerdict> Findings(GpuCheckResult latest, DateTime cutoff)
        {
            if (latest == null || latest.Info == null || latest.Info.Start < cutoff) return new List<GpuVerdict>();
            return latest.Warnings;
        }

        /// <summary>The stats, and what the verdicts' text needs besides them.</summary>
        sealed class Tally
        {
            public GpuCheckStats Stats = new GpuCheckStats();
            /// <summary>No limit flags (AMD, Intel): heat is worked out from temperatures and clocks.</summary>
            public bool Estimated;
            public int OverheatingSeconds;
            /// <summary>The usual second with a slow link under load, for the title.</summary>
            public GpuSample SlowLink;
            /// <summary>Averages over the CPU-limited seconds.</summary>
            public double? LimitedCpu, LimitedGpu;
            public bool CpuKnown;
        }

        static Tally Work(List<GpuSample> all, List<GpuSample> game, int vendor)
        {
            var t = new Tally();
            var s = t.Stats;
            s.Seconds = all.Count;
            s.CountedSeconds = game.Count;

            s.Load = Avg(game, x => x.Load);
            s.ClockMhz = Avg(game, x => x.ClockMhz);
            s.TempC = Avg(game, x => x.TempC);
            s.HotSpotC = Avg(game, x => x.HotSpotC);
            s.PowerW = Avg(game, x => x.PowerW);
            s.CpuThread = Avg(game, x => x.CpuThread);
            s.HotSpotGapC = Avg(game, x => x.HotSpotC - x.TempC);   // null unless both were read
            s.PeakClockMhz = Percentile(game.Where(x => x.ClockMhz.HasValue).Select(x => x.ClockMhz.Value), PeakClockPercentile);
            s.MaxClockMhz = Max(all, x => x.MaxClockMhz);
            s.MaxTempC = Max(game, x => x.TempC);
            s.MaxHotSpotC = Max(game, x => x.HotSpotC);
            s.PowerLimitW = Max(all, x => x.PowerLimitW);
            s.VramUsedMb = Max(game, x => x.VramUsedMb);
            s.VramTotalMb = Max(all, x => x.VramTotalMb);

            // Under load and not idle: the only seconds the link is judged by. At idle and light load every NVIDIA card
            // drops to Gen1 on purpose.
            var loaded = game.Where(x => x.Load >= SlowLinkLoad && !x.Has(GpuLimits.Idle)).ToList();
            s.PcieGen = Mode(loaded, x => x.PcieGen) ?? Mode(game, x => x.PcieGen);
            s.PcieLanes = Mode(loaded, x => x.PcieLanes) ?? Mode(game, x => x.PcieLanes);
            s.PcieMaxGen = all.Max(x => x.PcieMaxGen);
            s.PcieMaxLanes = all.Max(x => x.PcieMaxLanes);

            var flagged = game.Where(x => x.Flags.HasValue).ToList();
            t.Estimated = flagged.Count == 0;
            if (flagged.Count > 0)
            {
                t.OverheatingSeconds = flagged.Count(x => x.Has(GpuLimits.Overheating));
                s.OverheatingShare = Share(flagged, x => x.Has(GpuLimits.Overheating));
                s.HeatShare = Share(flagged, x => x.Has(GpuLimits.Temperature));
                s.PowerBrakeShare = Share(flagged, PowerBrake);
                s.PowerLimitShare = Share(flagged, x => x.Has(GpuLimits.PowerLimit));
            }
            else s.HeatShare = EstimatedHeat(game, s.PeakClockMhz, vendor);

            var link = loaded.Where(x => GenKnown(x) || LanesKnown(x)).ToList();
            s.SlowLinkShare = Share(link, SlowLink);
            t.SlowLink = link.Where(SlowLink).GroupBy(x => Tuple.Create(x.PcieGen, x.PcieLanes, x.PcieMaxGen, x.PcieMaxLanes))
                .OrderByDescending(g => g.Count()).Select(g => g.First()).FirstOrDefault();

            s.VramFullShare = Share(game.Where(x => x.VramUsedMb.HasValue && x.VramTotalMb > 0).ToList(),
                x => x.VramUsedMb.Value >= VramFullRatio * x.VramTotalMb.Value);

            var cpu = game.Where(x => x.CpuThread.HasValue).ToList();
            t.CpuKnown = cpu.Count > 0;
            s.CpuLimitedShare = Share(cpu, CpuLimited);
            var limited = cpu.Where(CpuLimited).ToList();
            t.LimitedCpu = Avg(limited, x => x.CpuThread);
            t.LimitedGpu = Avg(limited, x => x.Load);

            s.FrameCapShare = Share(game, FrameCapped);
            return t;
        }

        /// <summary>NVIDIA's power brake, or a hardware slowdown that isn't overheating (that flag comes with both).</summary>
        static bool PowerBrake(GpuSample x)
        {
            return x.Has(GpuLimits.PowerBrake) || (x.Has(GpuLimits.HardwareSlowdown) && !x.Has(GpuLimits.Overheating));
        }

        static bool GenKnown(GpuSample x) { return x.PcieGen.HasValue && x.PcieMaxGen.HasValue; }
        static bool LanesKnown(GpuSample x) { return x.PcieLanes.HasValue && x.PcieMaxLanes.HasValue; }
        static bool SlowLink(GpuSample x) { return x.PcieGen < x.PcieMaxGen || x.PcieLanes < x.PcieMaxLanes; }

        static bool CpuLimited(GpuSample x) { return x.CpuThread >= CpuBusyThread && x.Load < CpuLimitedGpuLoad; }

        /// <summary>The GPU had room, the CPU wasn't seen busy, and nothing held the card back.</summary>
        static bool FrameCapped(GpuSample x)
        {
            return x.Load < FrameCapGpuLoad && !(x.CpuThread >= FrameCapCpuThread) && !x.Has(HeldBack);
        }

        /// <summary>
        /// Without limit flags: the share of seconds hot enough to slow the card while its clock was below the check's own
        /// peak. Null when the temperatures or the clock weren't read.
        /// </summary>
        static double? EstimatedHeat(List<GpuSample> game, double? peak, int vendor)
        {
            if (!peak.HasValue) return null;
            var known = game.Where(x => x.ClockMhz.HasValue && (x.TempC.HasValue || x.HotSpotC.HasValue)).ToList();
            double fallen = peak.Value * (1 - HeatClockDrop);
            return Share(known, x => x.ClockMhz.Value <= fallen && Hot(x, vendor));
        }

        /// <summary>At the card's heat limit, by vendor.</summary>
        static bool Hot(GpuSample x, int vendor)
        {
            if (vendor == GpuKinds.Amd)
                return x.HotSpotC.HasValue ? x.HotSpotC.Value >= AmdHotSpotLimitC : x.TempC >= CoreLimitC;
            double core = vendor == GpuKinds.Intel ? CoreLimitC : NvidiaCoreLimitC;
            return x.HotSpotC >= HotSpotLimitC || x.TempC >= core;
        }

        // ---- verdicts ----

        const string Paste = "Replace the thermal paste (between the chip and its cooler).";

        static List<GpuVerdict> Verdicts(Tally t)
        {
            var s = t.Stats;
            var v = new List<GpuVerdict>();
            if (t.OverheatingSeconds >= OverheatingMinSeconds)
                v.Add(Verdict(GpuVerdictKind.Overheating, 3, "Overheating", "The card hit its emergency heat limit.", s.OverheatingShare,
                    "Clean the dust out.", "Check the case fans spin.", Paste));
            if (s.HeatShare >= HeatMinShare) v.Add(Heat(t));
            if (s.PowerBrakeShare >= PowerBrakeMinShare)
                v.Add(Verdict(GpuVerdictKind.PowerDelivery, 2, "Power brake " + Pct(s.PowerBrakeShare.Value) + " of the time",
                    "The power supply told the card to slow down.", s.PowerBrakeShare,
                    "Check the 12V cable at both ends.", "Use separate cables, not one split cable."));
            if (s.SlowLinkShare >= SlowLinkMinShare && t.SlowLink != null) v.Add(Link(t));
            if (s.VramFullShare >= VramFullMinShare)
                v.Add(Verdict(GpuVerdictKind.VramFull, 1, "VRAM full (" + Gb(s.VramUsedMb.Value) + " of " + Gb(s.VramTotalMb.Value) + " GB)",
                    "VRAM (video memory) was full " + Pct(s.VramFullShare.Value) + " of the time. Can cause stutter.", s.VramFullShare,
                    "Lower texture quality."));
            if (s.CpuLimitedShare >= CpuLimitedMinShare)
                v.Add(Verdict(GpuVerdictKind.CpuLimited, 1, "CPU-limited",
                    "One CPU thread at " + Pct0(t.LimitedCpu.Value) + ", GPU at " + Pct0(t.LimitedGpu.Value) + ". A faster graphics card won't help in this game.",
                    s.CpuLimitedShare));
            if (s.FrameCapShare >= FrameCapMinShare)
                v.Add(t.CpuKnown
                    ? Verdict(GpuVerdictKind.FrameCap, 0, "Frame cap or V-Sync on",
                        "GPU and CPU had time to spare. That's fine. V-Sync keeps frames in step with the screen.", s.FrameCapShare)
                    : Verdict(GpuVerdictKind.FrameCap, 0, "GPU had time to spare",
                        "A frame cap, V-Sync or the CPU held it back. No CPU reading to tell which.", s.FrameCapShare));
            if (v.Count == 0) v.Add(Verdict(GpuVerdictKind.FullSpeed, 0, "Full speed", "Nothing held the card back.", null));
            // Worst first; the same level in the order of section 4.
            return v.OrderByDescending(x => x.Level).ThenBy(x => (int)x.Kind).ToList();
        }

        static GpuVerdict Heat(Tally t)
        {
            var s = t.Stats;
            string title = (t.Estimated ? "Probably heat-limited " : "Heat-limited ") + Pct(s.HeatShare.Value) + " of the time";
            string detail;
            bool paste = false;
            if (s.MaxHotSpotC.HasValue)
            {
                detail = "Hot spot (hottest point on the chip) " + Deg(s.MaxHotSpotC.Value)
                    + (s.HotSpotGapC.HasValue ? ", " + Deg(s.HotSpotGapC.Value) + " above core." : ".");
                paste = s.HotSpotGapC >= PasteGapC;
            }
            else detail = s.MaxTempC.HasValue ? "Core " + Deg(s.MaxTempC.Value) + "." : "The card slowed down to stay cool.";
            var v = Verdict(GpuVerdictKind.Heat, 2, title, detail, s.HeatShare, "Clean the dust out.", "Improve case airflow.");
            if (paste) v.Steps.Add(Paste);
            v.Estimated = t.Estimated;
            return v;
        }

        static GpuVerdict Link(Tally t)
        {
            var x = t.SlowLink;
            bool gen = x.PcieGen < x.PcieMaxGen, lanes = x.PcieLanes < x.PcieMaxLanes;
            string title = gen && lanes ? "PCIe Gen" + x.PcieGen + " x" + x.PcieLanes + " under load (can do Gen" + x.PcieMaxGen + " x" + x.PcieMaxLanes + ")"
                : gen ? "PCIe Gen" + x.PcieGen + " under load (can do Gen" + x.PcieMaxGen + ")"
                : "GPU at x" + x.PcieLanes + " under load (can do x" + x.PcieMaxLanes + ")";
            return Verdict(GpuVerdictKind.SlowLink, 2, title,
                "PCIe (the connection between the card and the motherboard) was slower than card and slot allow " + Pct(t.Stats.SlowLinkShare.Value) + " of the time under load.",
                t.Stats.SlowLinkShare,
                "Put it in the top long slot.", "Push it all the way in.", "If it's on a riser cable, try without it.", "Set the slot to Auto in the BIOS.");
        }

        static GpuVerdict Verdict(GpuVerdictKind kind, int level, string title, string detail, double? share, params string[] steps)
        {
            var v = new GpuVerdict(kind, level, title, detail) { Share = share };
            v.Steps.AddRange(steps);
            return v;
        }

        /// <summary>
        /// "21 min · GPU 96% · 2,610 of 2,640 MHz · 74 °C (hot spot 86 °C) · 310 of 320 W · VRAM 9.1 of 16 GB". Leaves out
        /// what wasn't read.
        /// </summary>
        public static string StatsLine(GpuCheckStats s)
        {
            if (s == null) return "";
            var parts = new List<string>();
            if (s.CountedSeconds > 0) parts.Add(GameTime(s.CountedSeconds));
            if (s.Load.HasValue) parts.Add("GPU " + Pct0(s.Load.Value));
            if (s.ClockMhz.HasValue) parts.Add(Mhz(s.ClockMhz.Value) + (s.PeakClockMhz.HasValue ? " of " + Mhz(s.PeakClockMhz.Value) : "") + " MHz");
            if (s.TempC.HasValue) parts.Add(Deg(s.TempC.Value) + (s.HotSpotC.HasValue ? " (hot spot " + Deg(s.HotSpotC.Value) + ")" : ""));
            else if (s.HotSpotC.HasValue) parts.Add("hot spot " + Deg(s.HotSpotC.Value));
            if (s.PowerW.HasValue) parts.Add(Round(s.PowerW.Value).ToString(Inv) + (s.PowerLimitW.HasValue ? " of " + Round(s.PowerLimitW.Value).ToString(Inv) : "") + " W");
            if (s.VramUsedMb.HasValue) parts.Add("VRAM " + Gb(s.VramUsedMb.Value) + (s.VramTotalMb.HasValue ? " of " + Gb(s.VramTotalMb.Value) : "") + " GB");
            return string.Join(" · ", parts);
        }

        /// <summary>
        /// A check's length in the list and the report: its game time ("8 min"), the same number as its stats line. The
        /// recorded time when the game time isn't known.
        /// </summary>
        public static string Minutes(GpuCheckInfo info)
        {
            if (info == null) return "";
            if (info.GameSeconds.HasValue) return GameTime(info.GameSeconds.Value);
            return Math.Max(1, Round(info.Duration.TotalMinutes)).ToString(Inv) + " min";
        }

        /// <summary>"45 s", "8 min".</summary>
        static string GameTime(int seconds)
        {
            return seconds < 60 ? seconds.ToString(Inv) + " s" : Round(seconds / 60.0).ToString(Inv) + " min";
        }

        /// <summary>The card's maker from the header: its PCI vendor ID, else its name. 0 when unknown.</summary>
        internal static int VendorOf(GpuCheckInfo info)
        {
            if (info == null) return 0;
            return info.VendorId != 0 ? info.VendorId : VendorOf(info.Gpu);
        }

        /// <summary>The maker from a card's name: "NVIDIA GeForce RTX 4080 SUPER" is NVIDIA. 0 when unknown.</summary>
        internal static int VendorOf(string gpu)
        {
            string n = (gpu ?? "").ToUpperInvariant();
            if (n.Contains("NVIDIA") || n.Contains("GEFORCE") || n.Contains("RTX") || n.Contains("GTX") || n.Contains("QUADRO")) return GpuKinds.Nvidia;
            if (n.Contains("RADEON") || n.Contains("AMD")) return GpuKinds.Amd;
            if (n.Contains("INTEL")) return GpuKinds.Intel;
            return 0;
        }

        // ---- numbers ----

        static double? Avg(IEnumerable<GpuSample> list, Func<GpuSample, double?> f)
        {
            var v = list.Select(f).Where(x => x.HasValue && !double.IsNaN(x.Value)).Select(x => x.Value).ToList();
            return v.Count > 0 ? v.Average() : (double?)null;
        }

        static double? Max(IEnumerable<GpuSample> list, Func<GpuSample, double?> f)
        {
            var v = list.Select(f).Where(x => x.HasValue && !double.IsNaN(x.Value)).Select(x => x.Value).ToList();
            return v.Count > 0 ? v.Max() : (double?)null;
        }

        /// <summary>The most common value; the higher one on a tie. Null when none was read.</summary>
        static int? Mode(IEnumerable<GpuSample> list, Func<GpuSample, int?> f)
        {
            return list.Select(f).Where(x => x.HasValue).GroupBy(x => x.Value)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).Select(g => (int?)g.Key).FirstOrDefault();
        }

        /// <summary>Nearest-rank percentile, 0-1. Null for no values.</summary>
        static double? Percentile(IEnumerable<double> values, double p)
        {
            var v = values.Where(x => !double.IsNaN(x)).OrderBy(x => x).ToList();
            if (v.Count == 0) return null;
            int i = (int)Math.Ceiling(p * v.Count) - 1;
            return v[Math.Max(0, Math.Min(v.Count - 1, i))];
        }

        /// <summary>The share of the list that matches, 0-1; null for an empty list (nothing to tell from).</summary>
        static double? Share(IList<GpuSample> list, Func<GpuSample, bool> f)
        {
            return list.Count == 0 ? (double?)null : list.Count(f) / (double)list.Count;
        }

        static long Round(double v) { return (long)Math.Round(v, MidpointRounding.AwayFromZero); }

        /// <summary>A share as "34%".</summary>
        static string Pct(double share) { return Pct0(share * 100); }

        /// <summary>A percentage as "96%".</summary>
        static string Pct0(double percent) { return Round(percent).ToString(Inv) + "%"; }

        static string Deg(double c) { return Round(c).ToString(Inv) + " °C"; }

        static string Mhz(double mhz) { return Round(mhz).ToString("N0", Inv); }

        /// <summary>MB as GB: "9.1", "16".</summary>
        static string Gb(double mb)
        {
            double gb = mb / 1024;
            return gb >= 10 ? Round(gb).ToString(Inv) : gb.ToString("0.#", Inv);
        }
    }
}
