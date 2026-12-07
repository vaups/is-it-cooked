// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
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

            sb.AppendLine().AppendLine("CRASH TIMELINE (events per day, days with events only; app crashes left out)");
            var rows = CrashList.Build(r.Events, r.Dumps, cutoff, false).Where(CrashTimeline.Counts).ToList();
            if (rows.Count == 0) sb.AppendLine("No events in this range.");
            foreach (var day in rows.GroupBy(x => x.Time.Date).OrderBy(g => g.Key))
            {
                int serious = day.Count(x => x.Level >= 3), warn = day.Count(x => x.Level == 2);
                sb.AppendLine(string.Format("{0:yyyy-MM-dd}  {1,3}  {2}", day.Key, day.Count(), new string('#', Math.Min(day.Count(), 40))) +
                              "   (" + serious + " serious, " + warn + " warning" + (warn == 1 ? "" : "s") + ")");
            }

            sb.AppendLine().AppendLine("GAMES (crashes in the time range, likely cause, dumps and error reports)");
            foreach (var line in GameCrashes.ReportLines(r.Events, cutoff)) sb.AppendLine(line);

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
    }
}
