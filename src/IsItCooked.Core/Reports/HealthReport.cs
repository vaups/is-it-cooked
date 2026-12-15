// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace IsItCooked
{
    /// <summary>What goes into "Save full report".</summary>
    public class ReportInput
    {
        public DateTime Created = DateTime.Now;
        public string Inventory = "";
        /// <summary>The range the Overview shows; the findings should already be for this range.</summary>
        public TimeRange Range = TimeRange.Default;
        public IList<Finding> Findings = new List<Finding>();
        public IList<Reading> Readings = new List<Reading>();
        public IList<DumpInfo> Dumps = new List<DumpInfo>();
        public IList<CrashEvent> Events = new List<CrashEvent>();
        /// <summary>The first entry in Windows' System log, or null (see <see cref="EventScanner.LogStart"/>).</summary>
        public DateTime? LogStart;
        /// <summary>Driver, BIOS and Windows changes (all of them, not only the ones in the range).</summary>
        public IList<SystemChange> Changes = new List<SystemChange>();
        public IList<string> TestLogs = new List<string>();
        /// <summary>The newest GPU check, worked out, or null; and the one before it of the same game, or null.</summary>
        public GpuCheckResult LatestGpuCheck, PreviousGpuCheck;
        /// <summary>Every saved GPU check (headers only) and its marker (main verdict), newest first.</summary>
        public IList<GpuCheckInfo> GpuChecks = new List<GpuCheckInfo>();
        public IList<GpuCheckMarker> GpuCheckMarkers = new List<GpuCheckMarker>();
        /// <summary>The hard resets with what the power watch saw last (see <see cref="PowerWatch.Cuts"/>).</summary>
        public IList<PowerCut> PowerCuts = new List<PowerCut>();
    }

    /// <summary>The plain-text report people attach to a bug report or send to a friend who knows PCs.</summary>
    public static class HealthReport
    {
        public static string FileName(DateTime now) { return "IsItCooked-report-" + now.ToString("yyyyMMdd-HHmm") + ".txt"; }

        /// <summary>
        /// A finding's detail, numbered steps, then its links, commands and app pages, one per line (no indent). The report
        /// and the command line print these under the title; text can't be clicked, so links show their address.
        /// </summary>
        public static IEnumerable<string> Describe(Finding f)
        {
            if (!string.IsNullOrEmpty(f.Detail)) yield return f.Detail;
            int n = 0;
            foreach (var step in f.Steps ?? new List<string>()) yield return ++n + ". " + step;
            foreach (var a in f.Actions ?? new List<FindingAction>())
            {
                if (a == null) continue;
                switch (a.Kind)
                {
                    case ActionKind.OpenUrl: yield return a.Label + ": " + a.Target; break;
                    case ActionKind.CopyText: yield return "Command: " + a.Target; break;
                    case ActionKind.OpenPage: yield return "In the app: " + a.Label; break;
                }
            }
        }

        public static string Build(ReportInput r)
        {
            var range = r.Range ?? TimeRange.Default;
            DateTime cutoff = range.Cutoff(r.Created);
            var dumps = (r.Dumps ?? new List<DumpInfo>()).Where(d => (d.CrashTime ?? d.FileTime) >= cutoff).ToList();
            var events = (r.Events ?? new List<CrashEvent>()).Where(e => e.Category != "App crash" && e.Time >= cutoff).ToList();
            int older = CrashList.CountBefore(r.Events, r.Dumps, cutoff, false);

            var sb = new StringBuilder();
            sb.AppendLine("Is It Cooked? report " + r.Created);
            sb.AppendLine("Time range: " + range.Label + (cutoff > DateTime.MinValue ? " (from " + cutoff.ToString("yyyy-MM-dd HH:mm") + ")" : ""));
            if (older > 0) sb.AppendLine(Dates.Count(older, "older event") + " left out (before the time range).");
            if (CrashList.LogStartNote(r.LogStart, cutoff, r.Created).Length > 0)
                sb.AppendLine("Windows' logs start " + r.LogStart.Value.ToString("yyyy-MM-dd HH:mm") + ": nothing older to look at.");
            sb.AppendLine().AppendLine(r.Inventory).AppendLine("FINDINGS");
            foreach (var f in r.Findings)
            {
                sb.AppendLine("[" + f.Icon + "] " + f.Area + ": " + f.Title);
                foreach (var line in Describe(f)) sb.AppendLine("    " + line);
            }

            sb.AppendLine().AppendLine("CRASH TIMELINE (per day, each crash once, days with events only; app crashes left out)");
            var rows = CrashTimeline.OnePerCrash(CrashList.Build(r.Events, r.Dumps, cutoff, false).Where(CrashTimeline.Counts));
            if (rows.Count == 0) sb.AppendLine("No events in this range.");
            foreach (var day in rows.GroupBy(x => x.Time.Date).OrderBy(g => g.Key))
            {
                int serious = day.Count(x => x.Level >= 3), warn = day.Count(x => x.Level == 2);
                sb.AppendLine(string.Format("{0:yyyy-MM-dd}  {1,3}  {2}", day.Key, day.Count(), new string('#', Math.Min(day.Count(), 40))) +
                              "   (" + serious + " serious, " + warn + " warning" + (warn == 1 ? "" : "s") + ")");
            }

            sb.AppendLine().AppendLine("GAMES (crashes in the time range, likely cause, dumps and error reports)");
            foreach (var line in GameCrashes.ReportLines(r.Events, cutoff)) sb.AppendLine(line);

            sb.AppendLine().AppendLine("GPU CHECK (what held the graphics card back while gaming)");
            foreach (var line in GpuCheckLines(r, cutoff)) sb.AppendLine(line);

            var cuts = (r.PowerCuts ?? new List<PowerCut>()).Where(c => c != null && c.Time >= cutoff).OrderByDescending(c => c.Time).ToList();
            if (cuts.Count > 0)
            {
                sb.AppendLine().AppendLine("HARD RESETS (restart time, then the power watch's last readings before it)");
                foreach (var c in cuts)
                    sb.AppendLine(c.When + "  " + c.What.PadRight(13) + " " + (c.Last != null ? c.Last.Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "  " : "") + c.Before);
            }

            sb.AppendLine().AppendLine("DRIVER, BIOS AND WINDOWS CHANGES (newest first)");
            var changes = (r.Changes ?? new List<SystemChange>()).OrderByDescending(c => c.Time).ToList();
            if (changes.Count == 0) sb.AppendLine("None found.");
            foreach (var c in changes)
                sb.AppendLine(c.Time.ToString(c.Kind == ChangeKind.WindowsUpdate ? "yyyy-MM-dd      " : "yyyy-MM-dd HH:mm") + "  " + c.Name.PadRight(28) + " " +
                              (c.Current ? "[in use now] " : "") + (c.Approximate ? "[date = first seen] " : "") + c.Detail);

            sb.AppendLine().AppendLine("SENSORS (current / min / max)");
            foreach (var s in r.Readings.Where(s => !s.RecordOnly))
                sb.AppendLine(string.Format("{0,-8} {1,-30} {2,-34} {3,12} {4,12} {5,12}", s.Category, s.Device, s.Name, s.Fmt(s.Value), s.Fmt(s.Min), s.Fmt(s.Max)));
            sb.AppendLine().AppendLine("CRASH DUMPS");
            foreach (var d in dumps) sb.AppendLine(DumpAnalyzer.Format(d));
            sb.AppendLine("EVENTS (excluding app crashes)");
            foreach (var e in events)
                sb.AppendLine(e.Time.ToString("yyyy-MM-dd HH:mm:ss") + "  " + (e.Category ?? "").PadRight(14) + e.Summary);
            sb.AppendLine().AppendLine("TEST LOGS");
            foreach (var log in r.TestLogs) sb.AppendLine(log);
            return sb.ToString();
        }

        /// <summary>
        /// The GPU CHECK section: the latest check (its stats, verdicts and steps), what changed since the check before it of
        /// the same game, and one line per check in the time range.
        /// </summary>
        public static IEnumerable<string> GpuCheckLines(ReportInput r, DateTime cutoff)
        {
            var inv = CultureInfo.InvariantCulture;
            var c = r.LatestGpuCheck;
            if (c == null || c.Info == null) { yield return "None yet. Run one on Tests > GPU while you play."; yield break; }
            var i = c.Info;
            var about = new List<string> { i.Start.ToString("yyyy-MM-dd HH:mm", inv), CheckMinutes(i) };
            foreach (var part in new[] { i.Game, i.Gpu, Known(i.Driver) ? "driver " + i.Driver : "", Known(i.Bios) ? "BIOS " + i.Bios : "" })
                if (Known(part)) about.Add(part.Trim());
            yield return "Latest: " + string.Join(", ", about);
            if (Known(i.Note)) yield return "Note: " + i.Note.Trim();
            string stats = GpuCheck.StatsLine(c.Stats);
            if (Known(stats)) yield return stats;
            if (c.TooShort) yield return "Too short for a verdict.";
            foreach (var v in c.Verdicts)
            {
                yield return "[" + v.Icon + "] " + v.Title;
                foreach (var line in Describe(v)) yield return "    " + line;
            }

            var before = r.PreviousGpuCheck;
            if (before != null && before.Info != null)
            {
                var cmp = GpuCheckCompare.Compare(before, c, r.Changes);
                string line = GpuCheckCompare.Line(cmp);
                yield return "Since " + before.Info.Start.ToString("yyyy-MM-dd HH:mm", inv) + ": " + (Known(line) ? line : "about the same");
                foreach (var s in cmp.Stats.Where(x => x.Change != GpuChange.Same))
                    yield return "    " + s.Label + ": " + s.Older + " → " + s.Newer + (s.Change == GpuChange.Changed ? "" : " (" + s.Change.ToString().ToLowerInvariant() + ")");
                foreach (var v in cmp.Verdicts)
                    yield return "    " + v.Title + ": " + v.Change.ToString().ToLowerInvariant() + Shares(v.OlderShare, v.NewerShare);
                foreach (var b in cmp.Between) yield return "    In between: " + b;
                foreach (var n in cmp.Notes) yield return "    " + n;
            }

            var inRange = (r.GpuChecks ?? new List<GpuCheckInfo>()).Where(x => x != null && x.Start >= cutoff).OrderByDescending(x => x.Start).ToList();
            yield return "Checks in the time range: " + inRange.Count.ToString(inv);
            foreach (var x in inRange)
            {
                var m = (r.GpuCheckMarkers ?? new List<GpuCheckMarker>()).FirstOrDefault(k => k != null && SamePath(k.Path, x.Path));
                yield return x.Start.ToString("yyyy-MM-dd HH:mm", inv) + "  " + CheckMinutes(x).PadLeft(6) + "  " + (Known(x.Game) ? x.Game.Trim() : "-").PadRight(16) +
                             "  " + (m != null && Known(m.Title) ? m.Title : "-") + (x.Pinned ? "  [pinned]" : "");
            }
        }

        static string CheckMinutes(GpuCheckInfo i) { return GpuCheck.Minutes(i); }

        static string Shares(double? older, double? newer)
        {
            Func<double?, string> pct = s => s.HasValue ? Math.Round(s.Value * 100).ToString("0", CultureInfo.InvariantCulture) + "%" : "-";
            return older.HasValue || newer.HasValue ? " (" + pct(older) + " → " + pct(newer) + ")" : "";
        }

        static bool Known(string s) { return !string.IsNullOrWhiteSpace(s); }

        static bool SamePath(string a, string b) { return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }
}
