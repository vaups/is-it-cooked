// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>A "last N days" choice for crashes and errors. The id is what Settings stores.</summary>
    public sealed class TimeRange
    {
        public string Id { get; }
        public string Label { get; }
        /// <summary>How far back it reaches, or null for everything Windows still has.</summary>
        public TimeSpan? Length { get; }

        TimeRange(string id, string label, TimeSpan? length) { Id = id; Label = label; Length = length; }

        public static readonly TimeRange Day = new TimeRange("24h", "Last 24 hours", TimeSpan.FromHours(24));
        public static readonly TimeRange Week = new TimeRange("7d", "Last 7 days", TimeSpan.FromDays(7));
        public static readonly TimeRange Month = new TimeRange("30d", "Last 30 days", TimeSpan.FromDays(30));
        public static readonly TimeRange Quarter = new TimeRange("90d", "Last 90 days", TimeSpan.FromDays(90));
        public static readonly TimeRange HalfYear = new TimeRange("180d", "Last 180 days", TimeSpan.FromDays(180));
        public static readonly TimeRange Year = new TimeRange("365d", "Last 365 days", TimeSpan.FromDays(365));
        public static readonly TimeRange Everything = new TimeRange("all", "Everything", null);

        public static IReadOnlyList<TimeRange> Presets { get; } = new[] { Day, Week, Month, Quarter, HalfYear, Year, Everything };

        /// <summary>A year, as in 1.x.</summary>
        public static TimeRange Default { get { return Year; } }

        /// <summary>The preset with this id, or the default for anything unknown.</summary>
        public static TimeRange Parse(string id)
        {
            return Presets.FirstOrDefault(p => string.Equals(p.Id, (id ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) ?? Default;
        }

        /// <summary>The oldest time still inside the range.</summary>
        public DateTime Cutoff(DateTime now) { return Length.HasValue ? now - Length.Value : DateTime.MinValue; }

        /// <summary>Days of event logs to read for this range (whole days, rounded up).</summary>
        public int Days { get { return Length.HasValue ? (int)Math.Ceiling(Length.Value.TotalDays) : 100000; } }

        public override string ToString() { return Label; }
    }
}
