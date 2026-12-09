// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// Two GPU checks side by side: the change in each number, the verdicts that are new, gone, better or worse, the driver,
    /// BIOS and Windows changes in between (stated as facts, never as the cause), and a note when the card or game differs.
    /// All text uses the invariant culture: it reads the same under any Windows language setting.
    /// </summary>
    public static class GpuCheckCompare
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>One number of the compare table, before it becomes text.</summary>
        sealed class Row
        {
            public string Label;
            public double? Older, Newer;
            /// <summary>The number without its unit: "2,610".</summary>
            public Func<double, string> Format = Whole;
            /// <summary>" °C", " MHz", "%". A unit after a space is written once in the "vs last check" line: "104 → 88 °C".</summary>
            public string Unit = "";
            /// <summary>+1: higher is better. -1: lower is better. 0: neither, so it's always Same, unless <see cref="Neutral"/>.</summary>
            public int Better;
            /// <summary>
            /// A move of <see cref="Min"/> or more is worth showing but is neither better nor worse: Changed. GPU load drops
            /// with a frame cap or a CPU limit as well as with a problem.
            /// </summary>
            public bool Neutral;
            /// <summary>The smallest change that counts, so 74 → 75 °C stays Same.</summary>
            public double Min;
            /// <summary>What <see cref="Min"/> and the direction apply to, when it isn't the number itself (the PCIe link).</summary>
            public Func<double, double> Rank = v => v;
            /// <summary>A share of the time held back: these lead the "vs last check" line.</summary>
            public bool Share;

            public string Text(double? v) { return v.HasValue ? Format(v.Value) + Unit : "-"; }
        }

        /// <summary>
        /// <paramref name="older"/> is the earlier check. <paramref name="changes"/> are the driver, BIOS and Windows changes
        /// the last scan found (the app's AppState.Changes); the caller passes them in, so this reads nothing.
        /// </summary>
        public static GpuCheckComparison Compare(GpuCheckResult older, GpuCheckResult newer, IEnumerable<SystemChange> changes)
        {
            if (older != null && newer != null && older.Info != null && newer.Info != null && older.Info.Start > newer.Info.Start)
            {
                var swap = older; older = newer; newer = swap;
            }
            var c = new GpuCheckComparison { Older = older, Newer = newer };
            if (older == null || newer == null) return c;

            foreach (var r in Rows(older, newer))
                c.Stats.Add(new GpuStatChange { Label = r.Label, Older = r.Text(r.Older), Newer = r.Text(r.Newer), Change = Change(r) });
            c.Verdicts = VerdictChanges(older, newer);

            var a = older.Info ?? new GpuCheckInfo();
            var b = newer.Info ?? new GpuCheckInfo();
            c.Between = Between(a, b, changes);
            if (!a.SameGpu(b)) c.Notes.Add("Different graphics card.");
            // An unknown game might be the same one: only say so when both are known.
            if (Known(a.Game) && Known(b.Game) && !a.SameGame(b)) c.Notes.Add("Different games. Compare the same game and settings.");
            return c;
        }

        /// <summary>The check to compare <paramref name="check"/> with by default: the newest earlier check of the same game, or null.</summary>
        public static GpuCheckInfo Previous(GpuCheckInfo check, IEnumerable<GpuCheckInfo> all)
        {
            if (check == null || all == null) return null;
            return all.Where(o => o != null && o != check && o.Start < check.Start && check.SameGame(o))
                .OrderByDescending(o => o.Start).FirstOrDefault();
        }

        /// <summary>"Heat-limited 34% → 0% · Hot spot 104 → 88 °C": the biggest changes, for the "vs last check" line. Empty when nothing changed.</summary>
        public static string Line(GpuCheckComparison c)
        {
            if (c == null || c.Older == null || c.Newer == null) return "";
            // Time held back first (the verdicts rest on it, Overheating above all), then the numbers that moved most.
            var top = Rows(c.Older, c.Newer).Where(r => Change(r) != GpuChange.Same)
                .OrderByDescending(r => r.Share).ThenByDescending(r => r.Label == Overheating)
                .ThenByDescending(r => Math.Abs(r.Rank(r.Newer.Value) - r.Rank(r.Older.Value)) / Math.Max(r.Min, 1))
                .Take(2);
            return string.Join(" · ", top.Select(r =>
                r.Label + " " + (r.Unit.StartsWith(" ", StringComparison.Ordinal) ? r.Format(r.Older.Value) : r.Text(r.Older)) + " → " + r.Text(r.Newer)));
        }

        // ---- the numbers ----

        const string Overheating = "Overheating";

        static List<Row> Rows(GpuCheckResult older, GpuCheckResult newer)
        {
            var a = older.Stats ?? new GpuCheckStats();
            var b = newer.Stats ?? new GpuCheckStats();
            var rows = new List<Row>
            {
                new Row { Label = "Game time", Older = a.CountedSeconds / 60.0, Newer = b.CountedSeconds / 60.0, Unit = " min" },
                new Row { Label = "GPU load", Older = a.Load, Newer = b.Load, Unit = "%", Neutral = true, Min = 3 },
                new Row { Label = "Clock", Older = a.ClockMhz, Newer = b.ClockMhz, Unit = " MHz", Better = 1, Min = 50 },
                new Row { Label = "Temperature", Older = a.TempC, Newer = b.TempC, Unit = " °C", Better = -1, Min = 3 },
                new Row { Label = "Hot spot", Older = a.HotSpotC, Newer = b.HotSpotC, Unit = " °C", Better = -1, Min = 3 },
                new Row { Label = "Hot spot gap", Older = a.HotSpotGapC, Newer = b.HotSpotGapC, Unit = " °C", Better = -1, Min = 3 },
                new Row { Label = "Power", Older = a.PowerW, Newer = b.PowerW, Unit = " W" },
                new Row { Label = "VRAM", Older = a.VramUsedMb, Newer = b.VramUsedMb, Format = v => (v / 1024).ToString("0.#", Inv), Unit = " GB" },
                new Row { Label = "PCIe link", Older = Link(a), Newer = Link(b), Format = LinkText, Better = 1, Min = 1, Rank = LinkSpeed },
            };
            rows.RemoveAll(r => !r.Older.HasValue && !r.Newer.HasValue);

            // Time held back, only when there was some: "Heat-limited 0% → 0%" says nothing.
            var shares = new[]
            {
                ShareRow(Overheating, a.OverheatingShare, b.OverheatingShare, 0),
                ShareRow("Heat-limited", a.HeatShare, b.HeatShare, 2),
                ShareRow("Power brake", a.PowerBrakeShare, b.PowerBrakeShare, 1),
                ShareRow("Slow PCIe link", a.SlowLinkShare, b.SlowLinkShare, 2),
                ShareRow("VRAM full", a.VramFullShare, b.VramFullShare, 2),
                ShareRow("CPU-limited", a.CpuLimitedShare, b.CpuLimitedShare, 2),
            };
            rows.AddRange(shares.Where(r => (r.Older ?? 0) > 0 || (r.Newer ?? 0) > 0));
            return rows;
        }

        static Row ShareRow(string label, double? older, double? newer, double min)
        {
            return new Row { Label = label, Older = older * 100, Newer = newer * 100, Format = Percent, Unit = "%", Better = -1, Min = min, Share = true };
        }

        static GpuChange Change(Row r)
        {
            if ((r.Better == 0 && !r.Neutral) || !r.Older.HasValue || !r.Newer.HasValue) return GpuChange.Same;
            if (r.Format(r.Older.Value) == r.Format(r.Newer.Value)) return GpuChange.Same;   // never "74 → 74 °C, Worse"
            double d = r.Rank(r.Newer.Value) - r.Rank(r.Older.Value);
            if (Math.Abs(d) < r.Min) return GpuChange.Same;
            if (r.Neutral) return GpuChange.Changed;
            return d * r.Better > 0 ? GpuChange.Better : GpuChange.Worse;
        }

        static string Whole(double v) { return Math.Round(v, MidpointRounding.AwayFromZero).ToString("#,0", Inv); }

        /// <summary>"34", "&lt;1" for a moment, "0" for never.</summary>
        static string Percent(double v) { return v <= 0 ? "0" : v < 1 ? "<1" : Whole(v); }

        /// <summary>The PCIe link as one number, gen × 100 + lanes, so the table can carry it.</summary>
        static double? Link(GpuCheckStats s)
        {
            return s.PcieGen.HasValue && s.PcieLanes.HasValue ? s.PcieGen.Value * 100 + s.PcieLanes.Value : (double?)null;
        }

        static string LinkText(double v) { int n = (int)v; return "Gen" + (n / 100).ToString(Inv) + " x" + (n % 100).ToString(Inv); }

        /// <summary>Roughly what the link can carry: each PCIe version doubles the speed of a lane.</summary>
        static double LinkSpeed(double v) { int n = (int)v; return Math.Pow(2, Math.Max(0, n / 100 - 1)) * (n % 100); }

        // ---- the verdicts ----

        static List<GpuVerdictChange> VerdictChanges(GpuCheckResult older, GpuCheckResult newer)
        {
            var a = (older.Verdicts ?? new List<GpuVerdict>()).Where(v => v != null).ToList();
            var b = (newer.Verdicts ?? new List<GpuVerdict>()).Where(v => v != null).ToList();
            var list = new List<GpuVerdictChange>();
            // In the plan's order, which is roughly worst first.
            foreach (var kind in a.Select(v => v.Kind).Union(b.Select(v => v.Kind)).OrderBy(k => k))
            {
                var o = a.FirstOrDefault(v => v.Kind == kind);
                var n = b.FirstOrDefault(v => v.Kind == kind);
                // A verdict that isn't there still has its share in the stats: "Heat-limited 34% → 0%, Gone".
                double? os = o != null && o.Share.HasValue ? o.Share : StatShare(older.Stats, kind);
                double? ns = n != null && n.Share.HasValue ? n.Share : StatShare(newer.Stats, kind);
                GpuChange change;
                if (o == null) change = GpuChange.New;
                else if (n == null) change = GpuChange.Gone;
                else if (os.HasValue && ns.HasValue)
                {
                    double d = (ns.Value - os.Value) * 100;
                    change = Math.Abs(d) < (kind == GpuVerdictKind.Overheating ? 0.01 : 2) ? GpuChange.Same : d < 0 ? GpuChange.Better : GpuChange.Worse;
                }
                else change = n.Level < o.Level ? GpuChange.Better : n.Level > o.Level ? GpuChange.Worse : GpuChange.Same;
                if (change == GpuChange.Same) continue;
                list.Add(new GpuVerdictChange { Kind = kind, Title = ShortTitle(n ?? o), Change = change, OlderShare = os, NewerShare = ns });
            }
            return list;
        }

        static double? StatShare(GpuCheckStats s, GpuVerdictKind kind)
        {
            if (s == null) return null;
            switch (kind)
            {
                case GpuVerdictKind.Overheating: return s.OverheatingShare;
                case GpuVerdictKind.Heat: return s.HeatShare;
                case GpuVerdictKind.PowerDelivery: return s.PowerBrakeShare;
                case GpuVerdictKind.SlowLink: return s.SlowLinkShare;
                case GpuVerdictKind.VramFull: return s.VramFullShare;
                case GpuVerdictKind.CpuLimited: return s.CpuLimitedShare;
                case GpuVerdictKind.FrameCap: return s.FrameCapShare;
                default: return null;
            }
        }

        /// <summary>The verdict without its numbers: "Heat-limited", or "Probably heat-limited" when worked out without limit flags.</summary>
        static string ShortTitle(GpuVerdict v)
        {
            string name;
            switch (v.Kind)
            {
                case GpuVerdictKind.Overheating: name = Overheating; break;
                case GpuVerdictKind.Heat: name = "Heat-limited"; break;
                case GpuVerdictKind.PowerDelivery: name = "Power brake"; break;
                case GpuVerdictKind.SlowLink: name = "Slow PCIe link"; break;
                case GpuVerdictKind.VramFull: name = "VRAM full"; break;
                case GpuVerdictKind.CpuLimited: name = "CPU-limited"; break;
                case GpuVerdictKind.FrameCap: name = "Frame cap"; break;
                default: name = "Full speed"; break;
            }
            if (!v.Estimated) return name;
            // "Probably heat-limited", but "Probably VRAM full".
            return "Probably " + (name.Length > 1 && char.IsLower(name[1]) ? char.ToLowerInvariant(name[0]) + name.Substring(1) : name);
        }

        // ---- what changed in between ----

        /// <summary>
        /// The driver, BIOS and Windows changes after the older check and up to the newer one, oldest first. The change list
        /// is this PC's, so a check from someone else gets none. When the list misses a driver or BIOS change the two checks'
        /// headers show, that goes in too, without a date.
        /// </summary>
        static List<string> Between(GpuCheckInfo a, GpuCheckInfo b, IEnumerable<SystemChange> changes)
        {
            var lines = new List<KeyValuePair<DateTime, string>>();
            if (a.ReadOnly || b.ReadOnly) return new List<string>();
            DateTime from = a.End > a.Start ? a.End : a.Start, to = b.Start;
            var all = (changes ?? Enumerable.Empty<SystemChange>()).Where(c => c != null).OrderBy(c => c.Time).ToList();
            string cardA = DriverKey(a), cardB = DriverKey(b);
            bool driverSaid = false, biosSaid = false;
            var updates = new List<SystemChange>();
            foreach (var c in all.Where(c => c.Time > from && c.Time <= to))
            {
                switch (c.Kind)
                {
                    case ChangeKind.GpuDriver:
                    {
                        bool checkedCard = c.Key == cardA || c.Key == cardB;
                        // Both checks name the same driver: whatever the list says, it didn't change between them.
                        if (checkedCard && a.SameGpu(b) && Known(a.Driver) && a.Driver == b.Driver) continue;
                        string old = Version(all.LastOrDefault(x => x.Kind == c.Kind && x.Key == c.Key && x.Time < c.Time)) ?? (c.Key == cardA ? a.Driver : null);
                        lines.Add(Dated(c, Moved(c, old), to));
                        driverSaid |= checkedCard;
                        break;
                    }
                    case ChangeKind.Bios:
                    {
                        if (Known(a.Bios) && a.Bios == b.Bios) continue;
                        string old = Version(all.LastOrDefault(x => x.Kind == c.Kind && x.Time < c.Time)) ?? a.Bios;
                        lines.Add(Dated(c, Moved(c, old), to));
                        biosSaid = true;
                        break;
                    }
                    case ChangeKind.WindowsUpgrade: lines.Add(Dated(c, "Windows upgrade", to)); break;
                    default: updates.Add(c); break;
                }
            }
            // Monthly updates: one line, however many days.
            if (updates.Count == 1) lines.Add(Dated(updates[0], updates[0].Name, to));
            else if (updates.Count > 1)
                lines.Add(new KeyValuePair<DateTime, string>(updates[0].Time, "Windows updates (" + string.Join(", ", updates.Select(u => Dates.Short(u.Time, to))) + ")"));

            if (!driverSaid && a.SameGpu(b) && Known(a.Driver) && Known(b.Driver) && a.Driver != b.Driver)
                lines.Add(new KeyValuePair<DateTime, string>(to, VendorName(b) + " driver " + a.Driver + " → " + b.Driver));
            if (!biosSaid && Known(a.Bios) && Known(b.Bios) && a.Bios != b.Bios)
                lines.Add(new KeyValuePair<DateTime, string>(to, "BIOS " + a.Bios + " → " + b.Bios));
            return lines.OrderBy(l => l.Key).Select(l => l.Value).ToList();
        }

        static KeyValuePair<DateTime, string> Dated(SystemChange c, string text, DateTime now)
        {
            return new KeyValuePair<DateTime, string>(c.Time, text + " (" + Dates.Short(c.Time, now) + ")");
        }

        /// <summary>"NVIDIA driver 581.80 → 591.44", or the change's name when the old version isn't known.</summary>
        static string Moved(SystemChange c, string old)
        {
            string now = Version(c);
            if (now == null || !Known(old) || old.Trim() == now) return c.Name;
            return c.Name.Substring(0, c.Name.Length - now.Length).TrimEnd() + " " + old.Trim() + " → " + now;
        }

        /// <summary>"591.44" from "NVIDIA driver 591.44", "F13e" from "BIOS F13e".</summary>
        static string Version(SystemChange c)
        {
            if (c == null || string.IsNullOrEmpty(c.Name)) return null;
            string marker = c.Kind == ChangeKind.GpuDriver ? " driver " : c.Kind == ChangeKind.Bios ? "BIOS " : null;
            int at = marker == null ? -1 : c.Name.LastIndexOf(marker, StringComparison.Ordinal);
            if (at < 0) return null;
            string v = c.Name.Substring(at + marker.Length).Trim();
            return v.Length > 0 ? v : null;
        }

        /// <summary>The change-history key of the check's card, "gpu-10de-2702", or null without its IDs.</summary>
        static string DriverKey(GpuCheckInfo i)
        {
            if (i.VendorId == 0 || i.DeviceId == 0) return null;
            return "gpu-" + (i.VendorId & 0xFFFF).ToString("x4", Inv) + "-" + (i.DeviceId & 0xFFFF).ToString("x4", Inv);
        }

        static string VendorName(GpuCheckInfo i)
        {
            switch (i.VendorId)
            {
                case 0x10DE: return "NVIDIA";
                case 0x1002: return "AMD";
                case 0x8086: return "Intel";
                default: return "GPU";
            }
        }

        static bool Known(string s) { return !string.IsNullOrWhiteSpace(s); }
    }
}
