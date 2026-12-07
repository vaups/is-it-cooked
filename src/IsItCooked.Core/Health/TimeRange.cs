// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// The time range the Overview, Crashes &amp; errors and the saved report all use: "last N days", everything, or since a
    /// date. A "since" range can also follow a change the app can date (the GPU driver install, the last Windows upgrade, a
    /// BIOS update). It then moves with that change, so "since the GPU driver" always means the driver in use now.
    /// The id is what Settings stores.
    /// </summary>
    public sealed class TimeRange
    {
        public const string SincePrefix = "since:";

        public string Id { get; }
        public string Label { get; }
        /// <summary>How far back a "last N" range reaches.</summary>
        public TimeSpan? Length { get; }
        /// <summary>Where a "since" range starts, once known.</summary>
        public DateTime? Start { get; }
        /// <summary>For a range that follows a change: that change's <see cref="SystemChange.Key"/>. Otherwise null.</summary>
        public string ChangeKey { get; }

        TimeRange(string id, string label, TimeSpan? length, DateTime? start, string changeKey)
        {
            Id = id; Label = label; Length = length; Start = start; ChangeKey = changeKey;
        }

        public static readonly TimeRange Day = new TimeRange("24h", "Last 24 hours", TimeSpan.FromHours(24), null, null);
        public static readonly TimeRange Week = new TimeRange("7d", "Last 7 days", TimeSpan.FromDays(7), null, null);
        public static readonly TimeRange Month = new TimeRange("30d", "Last 30 days", TimeSpan.FromDays(30), null, null);
        public static readonly TimeRange Quarter = new TimeRange("90d", "Last 90 days", TimeSpan.FromDays(90), null, null);
        public static readonly TimeRange HalfYear = new TimeRange("180d", "Last 180 days", TimeSpan.FromDays(180), null, null);
        public static readonly TimeRange Everything = new TimeRange("all", "Everything", null, null, null);

        public static IReadOnlyList<TimeRange> Presets { get; } = new[] { Day, Week, Month, Quarter, HalfYear, Everything };

        /// <summary>180 days, as the findings have always used.</summary>
        public static TimeRange Default { get { return HalfYear; } }

        public bool IsSince { get { return Id.StartsWith(SincePrefix, StringComparison.Ordinal); } }

        /// <summary>A range that follows a change the scan hasn't dated yet (it is still running, or the change is gone).</summary>
        public bool NeedsResolving { get { return ChangeKey != null && Start == null; } }

        /// <summary>From the start of <paramref name="day"/> on.</summary>
        public static TimeRange OnDate(DateTime day)
        {
            return new TimeRange(SincePrefix + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), "Since " + Dates.Long(day), null, day.Date, null);
        }

        /// <summary>From <paramref name="change"/> on, following it when it changes again.</summary>
        public static TimeRange SinceChange(SystemChange change, DateTime now)
        {
            return new TimeRange(SincePrefix + change.Key, "Since " + change.SinceText(now), null, change.Time, change.Key);
        }

        /// <summary>The range with this id. Anything unknown gives the default.</summary>
        public static TimeRange Parse(string id)
        {
            string v = (id ?? "").Trim();
            var preset = Presets.FirstOrDefault(p => string.Equals(p.Id, v, StringComparison.OrdinalIgnoreCase));
            if (preset != null) return preset;
            if (!v.StartsWith(SincePrefix, StringComparison.OrdinalIgnoreCase)) return Default;
            string rest = v.Substring(SincePrefix.Length).Trim();
            DateTime day;
            if (DateTime.TryParseExact(rest, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out day)) return OnDate(day);
            string key = rest.ToLowerInvariant();
            if (SystemChange.IsValidKey(key)) return new TimeRange(SincePrefix + key, "Since " + SystemChange.DescribeKey(key), null, null, key);
            return Default;
        }

        /// <summary>
        /// The range with its change looked up again in <paramref name="changes"/> (the change in use now), or null when it
        /// isn't there. Ranges that don't follow a change come back as they are.
        /// </summary>
        public TimeRange Resolve(IEnumerable<SystemChange> changes, DateTime now)
        {
            if (ChangeKey == null) return this;
            var c = (changes ?? Enumerable.Empty<SystemChange>()).Where(x => x.Current && x.Key == ChangeKey).OrderByDescending(x => x.Time).FirstOrDefault();
            return c == null ? null : SinceChange(c, now);
        }

        /// <summary>The oldest time still inside the range. A change that isn't dated yet counts as the default range.</summary>
        public DateTime Cutoff(DateTime now)
        {
            if (Start.HasValue) return Start.Value;
            if (Length.HasValue) return now - Length.Value;
            return ChangeKey != null ? Default.Cutoff(now) : DateTime.MinValue;
        }

        /// <summary>For sentences: "in the last 30 days", "since Nov 20", or "on record" for everything.</summary>
        public string Phrase(DateTime now)
        {
            if (Start.HasValue) return "since " + Dates.Short(Start.Value, now);
            if (Length.HasValue) return "in the " + Label.ToLowerInvariant();
            return ChangeKey != null ? Default.Phrase(now) : "on record";
        }

        public override string ToString() { return Label; }
    }

    /// <summary>Dates as the app writes them in sentences: English month names, so "Dec 6" means the same everywhere.</summary>
    public static class Dates
    {
        static readonly CultureInfo En = CultureInfo.InvariantCulture;

        /// <summary>"Dec 6" in the current year, "Dec 6, 2025" otherwise.</summary>
        public static string Short(DateTime d, DateTime now) { return d.ToString(d.Year == now.Year ? "MMM d" : "MMM d, yyyy", En); }

        /// <summary>"Dec 6, 2026".</summary>
        public static string Long(DateTime d) { return d.ToString("MMM d, yyyy", En); }

        /// <summary>"5 hours", "1 day", "9 days", "3 months".</summary>
        public static string Span(TimeSpan t)
        {
            if (t.TotalHours < 1) return Count(Math.Max(1, (int)t.TotalMinutes), "minute");
            if (t.TotalDays < 1) return Count((int)t.TotalHours, "hour");
            if (t.TotalDays < 60) return Count((int)t.TotalDays, "day");
            if (t.TotalDays < 730) return Count((int)(t.TotalDays / 30.44), "month");
            return Count((int)(t.TotalDays / 365.25), "year");
        }

        /// <summary>"1 day", "3 days".</summary>
        public static string Count(int n, string thing) { return n + " " + thing + (n == 1 ? "" : "s"); }
    }
}
