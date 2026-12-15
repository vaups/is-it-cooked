// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace IsItCooked
{
    /// <summary>One second of the power watch: what the PC drew and how warm it ran. Null: no such sensor.</summary>
    public class PowerSample
    {
        public DateTime Time;
        public double? CpuW, CpuLoad, CpuC, GpuW, GpuLoad, GpuC, V12, V5, V33;

        /// <summary>The readings the Hardware tiles show, at this moment.</summary>
        public static PowerSample From(HardwareSnapshot s, DateTime now)
        {
            Func<Reading, double?> v = r => r != null && r.Value.HasValue && !double.IsNaN(r.Value.Value) ? r.Value : null;
            return new PowerSample
            {
                Time = now,
                CpuW = v(s.CpuPower), CpuLoad = v(s.CpuLoad), CpuC = v(s.CpuTemperature),
                GpuW = v(s.GpuPower), GpuLoad = v(s.GpuLoad), GpuC = v(s.GpuTemperature),
                V12 = v(s.Rail12), V5 = v(s.Rail5), V33 = v(s.Rail33)
            };
        }
    }

    /// <summary>The end of one watch that never stopped by itself: its last samples, oldest first.</summary>
    public class PowerTail
    {
        public string Path;
        public List<PowerSample> Samples = new List<PowerSample>();
        public DateTime End { get { return Samples[Samples.Count - 1].Time; } }
    }

    public enum PowerCutKind { Unknown, Froze, Overheated, RailDropped, UnderLoad, Idle }

    /// <summary>A hard reset, and what the power watch saw last (when it was on).</summary>
    public class PowerCut
    {
        /// <summary>When Windows started again and logged it. The PC died some time before.</summary>
        public DateTime Time { get; set; }
        /// <summary>The power button was held: the PC had frozen. No power supply does that.</summary>
        public bool Button { get; set; }
        /// <summary>The last sample before the PC died, or null: the watch was off.</summary>
        public PowerSample Last { get; set; }
        public PowerCutKind Kind { get; set; }
        /// <summary>"CPU + GPU 405 W · CPU 35% 78 °C · GPU 98% 71 °C", or why there is nothing.</summary>
        public string Before { get; set; } = "";

        public string When { get { return Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); } }
        /// <summary>
        /// When the last sample was taken: "21:56:49", with its date when that isn't the restart's; "" without a watch.
        /// Next to the restart's time it shows how long the PC was off, or that the readings are older than the reset.
        /// </summary>
        public string Seen
        {
            get { return Last == null ? "" : Last.Time.ToString(Last.Time.Date == Time.Date ? "HH:mm:ss" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture); }
        }
        public string What { get { return PowerWatch.Word(Kind); } }
    }

    /// <summary>
    /// "Power watch": a few readings saved every second, so a PC that dies without a blue screen still leaves a trace.
    /// A power supply has no sensor the app can read, and after a power cut Windows has logged nothing. What the PC was
    /// doing in its last seconds is the evidence there is: under load, hot, or idle; and the +12V rail when the board has it.
    /// No I/O here: <see cref="PowerWatchStore"/> has the files.
    /// </summary>
    public static class PowerWatch
    {
        public const string KernelPower = "Microsoft-Windows-Kernel-Power";
        /// <summary>How a hard reset with the power button starts in the event list (see <see cref="EventScanner"/>).</summary>
        public const string ButtonSummary = "Hard power-off with the power button";
        public const string OffNote = "Power watch off";

        /// <summary>The last seconds are what the PC was doing; the time before them is what's usual.</summary>
        public const int LastSeconds = 10;
        /// <summary>A CPU or a graphics card this busy, or this many watts for the two together, is load.</summary>
        public const double BusyLoad = 70, BusyWatts = 200;
        /// <summary>
        /// At or past where a CPU and a graphics card slow themselves down (95 to 100 °C and about 90 °C). They switch the
        /// PC off a little above that, and the last reading is up to a second old. A wrong "overheated" costs a look at the
        /// cooler; a wrong "under load" could cost a power supply.
        /// </summary>
        public const double CpuTooHot = 100, GpuTooHot = 95;
        /// <summary>
        /// +12V this far under its own usual value just before the end. Compared with itself, not with 12.0: boards
        /// read a few percent off.
        /// </summary>
        public const double RailDrop = 0.05;
        /// <summary>The app's last sample and Windows' own log entries can be this far apart and still be the same moment.</summary>
        static readonly TimeSpan Slack = TimeSpan.FromMinutes(1);

        /// <summary>A restart Windows didn't plan and has no blue screen for (Kernel-Power 41 without a stop code).</summary>
        public static bool IsHardReset(CrashEvent e)
        {
            return e != null && e.Source == KernelPower && !(e.Summary ?? "").StartsWith("Rebooted after");
        }

        public static string Word(PowerCutKind kind)
        {
            switch (kind)
            {
                case PowerCutKind.Froze: return "Froze";
                case PowerCutKind.Overheated: return "Overheated";
                case PowerCutKind.RailDropped: return "+12V dropped";
                case PowerCutKind.UnderLoad: return "Under load";
                case PowerCutKind.Idle: return "At idle";
                default: return "";
            }
        }

        /// <summary>
        /// Every hard reset, newest first, with the watch that ran into it. A watch belongs to the first unplanned restart
        /// after its last sample (a blue screen's restart counts, so its watch isn't handed to a later hard reset), and only
        /// if Windows logged nothing in between: when it did (<paramref name="ranBetween"/>), the app had stopped and the PC
        /// ran on.
        /// </summary>
        public static List<PowerCut> Cuts(IEnumerable<CrashEvent> events, IEnumerable<PowerTail> tails, Func<DateTime, DateTime, bool> ranBetween = null)
        {
            var restarts = (events ?? new CrashEvent[0]).Where(e => e != null && e.Source == KernelPower).OrderBy(e => e.Time).ToList();
            var seenBy = new Dictionary<CrashEvent, PowerTail>();
            foreach (var t in (tails ?? new PowerTail[0]).Where(t => t != null && t.Samples.Count > 0))
            {
                var next = restarts.FirstOrDefault(e => e.Time > t.End);
                PowerTail other;
                if (next != null && (!seenBy.TryGetValue(next, out other) || other.End < t.End)) seenBy[next] = t;
            }
            var cuts = new List<PowerCut>();
            foreach (var e in restarts.Where(IsHardReset))
            {
                PowerTail t;
                seenBy.TryGetValue(e, out t);
                if (t != null && RanOn(t.End, e.Time, ranBetween)) t = null;
                cuts.Add(Judge(e.Time, (e.Summary ?? "").StartsWith(ButtonSummary), t == null ? null : t.Samples));
            }
            return cuts.OrderByDescending(c => c.Time).ToList();
        }

        static bool RanOn(DateTime lastSample, DateTime restart, Func<DateTime, DateTime, bool> ranBetween)
        {
            DateTime from = lastSample + Slack, to = restart - Slack;
            if (ranBetween == null || to <= from) return false;
            try { return ranBetween(from, to); } catch { return false; }
        }

        /// <summary>What a hard reset was, from the watch's last samples (oldest first; null or empty: the watch was off).</summary>
        public static PowerCut Judge(DateTime restart, bool button, IList<PowerSample> samples)
        {
            var cut = new PowerCut { Time = restart, Button = button, Kind = button ? PowerCutKind.Froze : PowerCutKind.Unknown };
            if (samples == null || samples.Count == 0) { cut.Before = OffNote; return cut; }
            var last = samples[samples.Count - 1];
            DateTime edge = last.Time.AddSeconds(-LastSeconds);
            var end = samples.Where(s => s.Time > edge).ToList();
            var usual = Median(samples.Where(s => s.Time <= edge).Select(s => s.V12));
            // The highest of the last seconds: a power supply trips on the peak, and the very last reading may predate it.
            double? cpuC = Most(end.Select(s => s.CpuC)), gpuC = Most(end.Select(s => s.GpuC));
            double? cpuLoad = Most(end.Select(s => s.CpuLoad)), gpuLoad = Most(end.Select(s => s.GpuLoad));
            double? watts = Most(end.Select(s => s.CpuW.HasValue || s.GpuW.HasValue ? (s.CpuW ?? 0) + (s.GpuW ?? 0) : (double?)null));
            double? v12 = Least(end.Select(s => s.V12));
            bool dropped = v12.HasValue && usual.HasValue && v12.Value <= usual.Value * (1 - RailDrop);

            cut.Last = last;
            if (!button)
                cut.Kind = cpuC >= CpuTooHot || gpuC >= GpuTooHot ? PowerCutKind.Overheated
                         : dropped ? PowerCutKind.RailDropped
                         : cpuLoad >= BusyLoad || gpuLoad >= BusyLoad || watts >= BusyWatts ? PowerCutKind.UnderLoad
                         : cpuLoad.HasValue || gpuLoad.HasValue || watts.HasValue ? PowerCutKind.Idle : PowerCutKind.Unknown;

            var inv = CultureInfo.InvariantCulture;
            var parts = new List<string>();
            if (watts.HasValue) parts.Add((end.Any(s => s.CpuW.HasValue) ? end.Any(s => s.GpuW.HasValue) ? "CPU + GPU " : "CPU " : "GPU ") + watts.Value.ToString("0", inv) + " W");
            string cpu = Part("CPU", cpuLoad, cpuC), gpu = Part("GPU", gpuLoad, gpuC);
            if (cpu != null) parts.Add(cpu);
            if (gpu != null) parts.Add(gpu);
            if (v12.HasValue) parts.Add("+12V " + v12.Value.ToString("0.00", inv) + " V" + (dropped ? " (usually " + usual.Value.ToString("0.00", inv) + ")" : ""));
            cut.Before = parts.Count > 0 ? string.Join(" · ", parts.ToArray()) : "No readings";
            return cut;
        }

        /// <summary>"GPU 98% 71 °C", with whichever of the two there is, or null.</summary>
        static string Part(string name, double? load, double? temperature)
        {
            var inv = CultureInfo.InvariantCulture;
            if (!load.HasValue && !temperature.HasValue) return null;
            return name + (load.HasValue ? " " + load.Value.ToString("0", inv) + "%" : "") + (temperature.HasValue ? " " + temperature.Value.ToString("0", inv) + " °C" : "");
        }

        static double? Most(IEnumerable<double?> values) { var v = values.Where(x => x.HasValue).Select(x => x.Value).ToList(); return v.Count > 0 ? v.Max() : (double?)null; }
        static double? Least(IEnumerable<double?> values) { var v = values.Where(x => x.HasValue).Select(x => x.Value).ToList(); return v.Count > 0 ? v.Min() : (double?)null; }

        static double? Median(IEnumerable<double?> values)
        {
            var v = values.Where(x => x.HasValue).Select(x => x.Value).OrderBy(x => x).ToList();
            return v.Count > 0 ? v[v.Count / 2] : (double?)null;
        }
    }
}
