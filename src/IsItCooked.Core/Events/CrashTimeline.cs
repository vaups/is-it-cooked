// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    public enum TimelineUnit { Hour, Day, Week, Month }

    /// <summary>One bar of the crash timeline: the rows of the Crashes &amp; errors list in one hour, day, week or month.</summary>
    public sealed class TimelineBucket
    {
        public DateTime Start, End;
        public string Label = "";
        public List<CrashRow> Rows = new List<CrashRow>();
        public List<SystemChange> Changes = new List<SystemChange>();
        /// <summary>Problems (red): blue screens, hard resets, crash dumps, GPU driver and hardware errors.</summary>
        public int Serious { get { return Rows.Count(r => r.Level >= 3); } }
        /// <summary>Warnings (amber).</summary>
        public int Warnings { get { return Rows.Count(r => r.Level == 2); } }
        /// <summary>App crashes and notes (grey).</summary>
        public int Other { get { return Rows.Count(r => r.Level < 2); } }
        public int Total { get { return Rows.Count; } }

        /// <summary>"Dec 6: 3 events (2 serious, 1 warning). NVIDIA driver 621.47 installed Dec 6, 02:27."</summary>
        public string Describe(DateTime now)
        {
            string text = Label + ": ";
            if (Total == 0) text += "no events.";
            else
            {
                var parts = new List<string>();
                if (Serious > 0) parts.Add(Serious + " serious");
                if (Warnings > 0) parts.Add(Dates.Count(Warnings, "warning"));
                if (Other > 0) parts.Add(Other + " other");
                text += Dates.Count(Total, "event") + " (" + string.Join(", ", parts) + ").";
            }
            foreach (var c in Changes) text += " " + c.Describe(now) + ".";
            return text;
        }
    }

    public sealed class Timeline
    {
        public TimelineUnit Unit;
        public DateTime From, To;
        public List<TimelineBucket> Buckets = new List<TimelineBucket>();
        /// <summary>Changes inside the range, oldest first.</summary>
        public List<SystemChange> Changes = new List<SystemChange>();
        public int Max { get { return Buckets.Count == 0 ? 0 : Buckets.Max(b => b.Total); } }
        public int Total { get { return Buckets.Sum(b => b.Total); } }
        public string UnitName { get { return Unit.ToString().ToLowerInvariant(); } }

        /// <summary>"14 events on 6 days. Most recent: Dec 6." or "No events in this range."</summary>
        public string Summary(DateTime now)
        {
            int active = Buckets.Count(b => b.Total > 0);
            if (active == 0) return "No events in this range.";
            var last = Buckets.Last(b => b.Total > 0);
            return Dates.Count(Total, "event") + " in " + Dates.Count(active, UnitName) + ". Most recent: " + last.Label + ".";
        }
    }

    /// <summary>Counts the Crashes &amp; errors rows per hour, day, week or month, and places the driver, BIOS and Windows changes.</summary>
    public static class CrashTimeline
    {
        /// <summary>Notes such as "crash dump was written" or "could not read a log" are not events of their own.</summary>
        public static bool Counts(CrashRow r)
        {
            return !(r.Event != null && r.Event.Category == "Info" && r.Event.Severity == 0);
        }

        /// <summary>
        /// Buckets from <paramref name="cutoff"/> (or the oldest row, for everything) to <paramref name="now"/>. Hours up to two
        /// days, days up to 200 days, then weeks, then months, so the bars stay wide enough to see and click.
        /// </summary>
        public static Timeline Build(IEnumerable<CrashRow> rows, IEnumerable<SystemChange> changes, DateTime cutoff, DateTime now)
        {
            var list = (rows ?? Enumerable.Empty<CrashRow>()).Where(r => Counts(r) && r.Time >= cutoff && r.Time <= now).OrderBy(r => r.Time).ToList();
            DateTime from = cutoff;
            if (from == DateTime.MinValue) from = list.Count > 0 ? list[0].Time : now.AddDays(-30);
            if (from > now) from = now;
            double days = (now - from).TotalDays;
            var unit = days <= 2 ? TimelineUnit.Hour : days <= 200 ? TimelineUnit.Day : days <= 1400 ? TimelineUnit.Week : TimelineUnit.Month;

            var t = new Timeline { Unit = unit, From = from, To = now };
            for (DateTime s = Floor(from, unit); s <= now; s = Next(s, unit))
                t.Buckets.Add(new TimelineBucket { Start = s, End = Next(s, unit), Label = Label(s, unit, now) });
            if (t.Buckets.Count == 0) return t;

            foreach (var r in list) Find(t, r.Time).Rows.Add(r);
            t.Changes = (changes ?? Enumerable.Empty<SystemChange>()).Where(c => c.Time >= from && c.Time <= now).OrderBy(c => c.Time).ToList();
            foreach (var c in t.Changes) Find(t, c.Time).Changes.Add(c);
            return t;
        }

        static TimelineBucket Find(Timeline t, DateTime time)
        {
            // Buckets are in order and touch, so the last one that starts at or before the time holds it.
            var b = t.Buckets[0];
            foreach (var x in t.Buckets) { if (x.Start <= time) b = x; else break; }
            return b;
        }

        static DateTime Floor(DateTime d, TimelineUnit u)
        {
            switch (u)
            {
                case TimelineUnit.Hour: return new DateTime(d.Year, d.Month, d.Day, d.Hour, 0, 0);
                case TimelineUnit.Day: return d.Date;
                case TimelineUnit.Week: return d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7));   // Monday
                default: return new DateTime(d.Year, d.Month, 1);
            }
        }

        static DateTime Next(DateTime d, TimelineUnit u)
        {
            switch (u)
            {
                case TimelineUnit.Hour: return d.AddHours(1);
                case TimelineUnit.Day: return d.AddDays(1);
                case TimelineUnit.Week: return d.AddDays(7);
                default: return d.AddMonths(1);
            }
        }

        static string Label(DateTime s, TimelineUnit u, DateTime now)
        {
            switch (u)
            {
                case TimelineUnit.Hour: return Dates.Short(s, now) + ", " + s.ToString("HH:00");
                case TimelineUnit.Day: return Dates.Short(s, now);
                case TimelineUnit.Week: return "Week of " + Dates.Short(s, now);
                default: return s.ToString("MMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
            }
        }
    }
}
