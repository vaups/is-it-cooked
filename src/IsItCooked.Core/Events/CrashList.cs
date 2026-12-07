// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace IsItCooked
{
    /// <summary>One row on the Crashes &amp; errors page: an event from Windows' logs or a crash dump.</summary>
    public class CrashRow
    {
        public DateTime Time { get; }
        public string When { get { return Time.ToString("yyyy-MM-dd HH:mm"); } }
        public string Type { get; }
        public string Source { get; }
        public string What { get; }
        /// <summary>0 OK .. 3 problem, as for findings.</summary>
        public int Level { get; }
        public Tone Tone { get { return Levels.ToTone(Level); } }
        public CrashEvent Event { get; }
        public DumpInfo Dump { get; }

        public CrashRow(CrashEvent e)
        {
            Event = e; Time = e.Time; Type = e.Category; Source = e.Source; What = e.Summary;
            Level = e.Severity == 2 ? 3 : e.Severity == 1 ? 2 : 0;
        }

        public CrashRow(DumpInfo d)
        {
            Dump = d; Time = d.CrashTime ?? d.FileTime; Type = "Crash dump"; Source = System.IO.Path.GetFileName(d.Path);
            What = string.Format("0x{0:X} {1}{2}", d.BugCheck, d.BugCheckName, d.FaultLabel != null ? "  → " + d.FaultLabel : "");
            Level = 3;
        }

        /// <summary>What a screen reader says for the row.</summary>
        public override string ToString() { return When + ", " + Type + ", " + Source + ": " + What; }

        /// <summary>The text for the details box under the list.</summary>
        public string Details()
        {
            string text = Dump != null ? DumpAnalyzer.Format(Dump) : Event.Summary + "\n\n" + Event.Detail;
            return text.Replace("\r", "").Replace("\n", Environment.NewLine);
        }
    }

    public static class CrashList
    {
        /// <summary>Events and dumps from <paramref name="cutoff"/> on, newest first. App crashes only when asked for: they are rarely the PC's fault.</summary>
        public static List<CrashRow> Build(IEnumerable<CrashEvent> events, IEnumerable<DumpInfo> dumps, DateTime cutoff, bool includeAppCrashes)
        {
            var rows = new List<CrashRow>();
            foreach (var e in events ?? Enumerable.Empty<CrashEvent>())
                if (e.Time >= cutoff && (includeAppCrashes || e.Category != "App crash")) rows.Add(new CrashRow(e));
            foreach (var d in dumps ?? Enumerable.Empty<DumpInfo>())
            {
                var row = new CrashRow(d);
                if (row.Time >= cutoff) rows.Add(row);
            }
            return rows.OrderByDescending(r => r.Time).ToList();
        }

        /// <summary>How many rows the list would have from before <paramref name="cutoff"/>: "12 older hidden".</summary>
        public static int CountBefore(IEnumerable<CrashEvent> events, IEnumerable<DumpInfo> dumps, DateTime cutoff, bool includeAppCrashes)
        {
            return Build(events, dumps, DateTime.MinValue, includeAppCrashes).Count(r => r.Time < cutoff && CrashTimeline.Counts(r));
        }

        /// <summary>"12 older hidden" next to the range picker, or "" when there are none.</summary>
        public static string HiddenNote(int older)
        {
            return older <= 0 ? "" : older + " older hidden";
        }

        /// <summary>
        /// "Logs start Oct 15" when Windows' log begins inside the range: nothing older is there to find, so a quiet start
        /// doesn't mean the PC was fine. Empty otherwise.
        /// </summary>
        public static string LogStartNote(DateTime? logStart, DateTime cutoff, DateTime now)
        {
            return logStart.HasValue && logStart.Value > cutoff.AddDays(1) ? "Logs start " + Dates.Short(logStart.Value, now) : "";
        }
    }
}
