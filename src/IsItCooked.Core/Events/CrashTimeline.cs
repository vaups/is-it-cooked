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
        /// <summary>GPU checks that started in this bucket.</summary>
        public List<GpuCheckMarker> Checks = new List<GpuCheckMarker>();
        /// <summary>Crashes (red): blue screens, hard resets, crash dumps, GPU driver and hardware errors.</summary>
        public int Serious { get { return Rows.Count(r => r.Level >= 3); } }
        /// <summary>Warnings (amber).</summary>
        public int Warnings { get { return Rows.Count(r => r.Level == 2); } }
        /// <summary>App crashes (grey), on Crashes &amp; errors when its box is ticked.</summary>
        public int Other { get { return Rows.Count(r => r.Level < 2); } }
        public int Total { get { return Rows.Count; } }

        /// <summary>"Dec 6: 2 crashes, 1 warning. NVIDIA driver 621.47 installed. GPU check: Full speed." or "Dec 5: none."</summary>
        public string Describe(DateTime now)
        {
            string text = Label + ": " + (Total == 0 ? "none" : Timeline.Counts(Serious, Warnings, Other));
            // Changes and checks in the order they happened (a driver install, then the check that tests it).
            var notes = Changes.Select(c => new KeyValuePair<DateTime, string>(c.Time, c.Short()))
                .Concat(Checks.Select(g => new KeyValuePair<DateTime, string>(g.Time, "GPU check" + (string.IsNullOrEmpty(g.Title) ? "" : ": " + g.Title))))
                .OrderBy(n => n.Key);
            foreach (var n in notes) text += ". " + n.Value;
            return text + ".";
        }
    }

    public sealed class Timeline
    {
        public TimelineUnit Unit;
        public DateTime From, To;
        public List<TimelineBucket> Buckets = new List<TimelineBucket>();
        /// <summary>Changes inside the range, oldest first.</summary>
        public List<SystemChange> Changes = new List<SystemChange>();
        /// <summary>GPU checks inside the range, oldest first. Their own marker, not a change: never a "since" range.</summary>
        public List<GpuCheckMarker> Checks = new List<GpuCheckMarker>();
        public int Max { get { return Buckets.Count == 0 ? 0 : Buckets.Max(b => b.Total); } }
        public int Total { get { return Buckets.Sum(b => b.Total); } }
        public string UnitName { get { return Unit.ToString().ToLowerInvariant(); } }

        /// <summary>"17 crashes, 2 warnings. Last one Dec 2." or "" when there are none (the chart says so).</summary>
        public string Summary(DateTime now)
        {
            if (Total == 0) return "";
            var last = Buckets.Last(b => b.Total > 0).Rows.Max(r => r.Time);
            return Counts(Buckets.Sum(b => b.Serious), Buckets.Sum(b => b.Warnings), Buckets.Sum(b => b.Other)) +
                ". Last one " + Dates.Short(last, now) + (Unit == TimelineUnit.Hour ? ", " + last.ToString("HH:mm") : "") + ".";
        }

        /// <summary>"2 crashes, 1 warning, 3 app crashes", leaving out zeros.</summary>
        public static string Counts(int crashes, int warnings, int appCrashes)
        {
            var parts = new List<string>();
            if (crashes > 0) parts.Add(Dates.Count(crashes, "crash", "crashes"));
            if (warnings > 0) parts.Add(Dates.Count(warnings, "warning"));
            if (appCrashes > 0) parts.Add(Dates.Count(appCrashes, "app crash", "app crashes"));
            return string.Join(", ", parts);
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

        /// <summary>As above, with GPU checks as markers (<see cref="Timeline.Checks"/>, <see cref="TimelineBucket.Checks"/>).</summary>
        public static Timeline Build(IEnumerable<CrashRow> rows, IEnumerable<SystemChange> changes, IEnumerable<GpuCheckMarker> checks, DateTime cutoff, DateTime now)
        {
            var t = Build(rows, changes, cutoff, now);
            if (t.Buckets.Count == 0) return t;
            // Only the checks inside the range, like the changes. They never become a change, so never a "since" range.
            t.Checks = (checks ?? Enumerable.Empty<GpuCheckMarker>()).Where(c => c != null && c.Time >= t.From && c.Time <= now).OrderBy(c => c.Time).ToList();
            foreach (var c in t.Checks) Find(t, c.Time).Checks.Add(c);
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
