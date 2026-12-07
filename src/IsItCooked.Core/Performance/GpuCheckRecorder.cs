// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;

namespace IsItCooked
{
    /// <summary>
    /// Records a GPU check: one <see cref="GpuSample"/> per sensor update, for the main graphics card. The sensor thread calls
    /// <see cref="Add"/>; the window reads <see cref="Progress"/>. It counts game time and stops by itself after
    /// <see cref="GpuCheck.MaxSeconds"/>. It only reads: nothing on the PC changes, and nothing is saved here
    /// (<see cref="GpuCheckStore.Save"/> does that). Safe to use from two threads.
    /// </summary>
    public sealed class GpuCheckRecorder
    {
        /// <summary>How often the programs using the GPU are read. Their totals only pick the game, so every few seconds is plenty.</summary>
        public const int ProgramReadMs = 5000;

        readonly object gate = new object();
        readonly GpuCheckInfo info;
        readonly DateTime started;
        readonly List<GpuSample> samples = new List<GpuSample>();
        /// <summary>The program in front at each sample: null when not read, "" for none. Kept here, not in the file.</summary>
        readonly List<string> fronts = new List<string>();
        int counted;
        /// <summary>The game the samples were last marked for (<see cref="GpuSample.GameInFront"/>).</summary>
        string countedFor;
        bool done, headerDone;

        // Only a check made by Start has these: what it read from the PC, the timer that reads the programs using the GPU (see
        // FrontProgram and Leader) and the CPU counters.
        GpuCheckSetup setup;
        Timer programTimer;
        CpuThreadCounters cpuCounters;

        /// <summary>
        /// A recorder with its header filled in by the caller; it reads nothing from the PC. For tests and the command line.
        /// </summary>
        public GpuCheckRecorder(GpuCheckInfo info, DateTime now)
        {
            this.info = info ?? new GpuCheckInfo();
            if (this.info.Start == default(DateTime)) this.info.Start = now;
            started = now;
        }

        // ---- Read once per check, copied into every sample. Start fills them for the main card; tests set them by hand. ----

        /// <summary>NVML's highest clock, NVIDIA only. Set before the first <see cref="Add"/>.</summary>
        public double? MaxClockMhz { get; set; }
        /// <summary>The power limit in force, NVIDIA only.</summary>
        public double? PowerLimitW { get; set; }
        /// <summary>The most PCIe version and lanes card and slot allow.</summary>
        public int? PcieMaxGen { get; set; }
        public int? PcieMaxLanes { get; set; }

        /// <summary>The program whose window is in front ("cs2.exe", "" for none). Start sets it; null: not read.</summary>
        internal Func<string> FrontProgram { get; set; }
        /// <summary>The program using the GPU most so far: the game. Start sets it; the header's game wins when set.</summary>
        internal Func<string> Leader { get; set; }

        /// <summary>
        /// Starts a check now. Reads what stays the same for the whole check (the card's name and IDs, driver, BIOS, NVML's
        /// maximum clock and power limit, the PCIe maximum) and starts watching which program uses the GPU. Never throws.
        /// Can take a few seconds (Windows' GPU counters took 4.5 s to open on the test PC): call it off the UI thread.
        /// </summary>
        public static GpuCheckRecorder Start(string note, DateTime now)
        {
            var clock = Stopwatch.StartNew();
            GpuCheckSetup setup = null;
            GpuProcesses programs = null;
            CpuThreadCounters cpu = null;
            try { setup = GpuCheckSetup.Read(); } catch { }
            try { programs = new GpuProcesses(); programs.Sample(); } catch { programs = null; }   // the slow first read
            try { cpu = CpuThreadCounters.Open(); } catch { }
            DateTime begin = now + clock.Elapsed;   // recording starts once the setup has been read
            var r = new GpuCheckRecorder(new GpuCheckInfo { App = AppInfo.Version, Start = begin, Note = OneLine(note) }, begin)
            {
                setup = setup, cpuCounters = cpu,
            };
            if (programs != null)
            {
                r.FrontProgram = programs.InFront;
                r.Leader = () => programs.Top;
                try { r.programTimer = new Timer(_ => programs.Sample(), null, ProgramReadMs, ProgramReadMs); } catch { }
            }
            return r;
        }

        /// <summary>The header so far. The end time and the game are filled in when it stops.</summary>
        public GpuCheckInfo Info { get { return info; } }

        /// <summary>One sensor update (on the sensor thread). <paramref name="mainGpu"/> is <see cref="HardwareSnapshot.MainGpu"/>.</summary>
        public void Add(IList<Reading> readings, string mainGpu, DateTime now)
        {
            lock (gate)
            {
                if (done) return;
                double elapsed = (now - started).TotalSeconds;
                if (elapsed >= GpuCheck.MaxSeconds) { Finish(now); return; }
                if (!headerDone && !string.IsNullOrEmpty(mainGpu))
                {
                    if (string.IsNullOrEmpty(info.Gpu)) info.Gpu = CardName(mainGpu);
                    if (setup != null) setup.Apply(this, info.Gpu);
                    headerDone = true;
                }
                var s = ToSample(readings, mainGpu);
                if (!s.CpuThread.HasValue && cpuCounters != null) s.CpuThread = cpuCounters.Busiest();
                s.MaxClockMhz = MaxClockMhz;
                s.PowerLimitW = PowerLimitW;
                s.PcieMaxGen = PcieMaxGen;
                s.PcieMaxLanes = PcieMaxLanes;
                // Whole seconds since the start; a missed update leaves a gap, and two updates never share a second.
                int t = Math.Max(0, (int)Math.Round(elapsed, MidpointRounding.AwayFromZero));
                if (samples.Count > 0 && t <= samples[samples.Count - 1].Time) t = samples[samples.Count - 1].Time + 1;
                s.Time = t;
                samples.Add(s);
                fronts.Add(Front());
                string game = Game();
                if (game != countedFor) Recount(game);
                else
                {
                    Mark(samples.Count - 1, game);
                    if (GpuCheck.IsCounted(s)) counted++;
                }
            }
        }

        /// <summary>The game so far: the header's, else the program using the GPU most. "" when there's none yet.</summary>
        string Game()
        {
            if (!string.IsNullOrEmpty(info.Game)) return info.Game;
            if (Leader == null) return "";
            try { return Leader() ?? ""; } catch { return ""; }
        }

        string Front()
        {
            if (FrontProgram == null) return null;
            try { return FrontProgram() ?? ""; } catch { return ""; }
        }

        /// <summary>
        /// Marks every sample for this game and counts the game time again. The program using the GPU most can change while
        /// recording (the browser leads until the game has run a while), so the seconds in front are only final at the end.
        /// </summary>
        void Recount(string game)
        {
            countedFor = game;
            counted = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                Mark(i, game);
                if (GpuCheck.IsCounted(samples[i])) counted++;
            }
        }

        void Mark(int i, string game)
        {
            string front = fronts[i];
            samples[i].GameInFront = front == null ? (bool?)null : game.Length > 0 && string.Equals(front, game, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Stops it now (the Stop button). Safe to call twice.</summary>
        public void Stop(DateTime now)
        {
            lock (gate) if (!done) Finish(now);
        }

        void Finish(DateTime now)
        {
            done = true;
            info.End = now;
            if (programTimer != null) { try { programTimer.Dispose(); } catch { } programTimer = null; }
            if (string.IsNullOrEmpty(info.Game)) info.Game = Game();
            Recount(info.Game);
            if (cpuCounters != null) { cpuCounters.Dispose(); cpuCounters = null; }
        }

        /// <summary>Stopped, by <see cref="Stop"/> or by itself after <see cref="GpuCheck.MaxSeconds"/>.</summary>
        public bool Done { get { lock (gate) return done; } }

        public GpuCheckProgress Progress
        {
            get
            {
                lock (gate)
                {
                    var last = samples.LastOrDefault();
                    return new GpuCheckProgress
                    {
                        Running = !done,
                        Elapsed = (done ? info.End : DateTime.Now) - started,
                        CountedSeconds = counted,
                        Load = last != null ? last.Load : null,
                        TempC = last != null ? last.TempC : null,
                    };
                }
            }
        }

        /// <summary>Under <see cref="GpuCheck.MinCountedSeconds"/> of game time: it won't be saved.</summary>
        public bool TooShort { get { lock (gate) return counted < GpuCheck.MinCountedSeconds; } }

        /// <summary>A copy of the samples so far.</summary>
        public List<GpuSample> Samples { get { lock (gate) return samples.ToList(); } }

        /// <summary>The check to save: the header (with the end time and the game) and a copy of the samples.</summary>
        public GpuCheckFile ToFile()
        {
            lock (gate) return new GpuCheckFile { Info = info, Samples = samples.ToList() };
        }

        /// <summary>Used by tests: a setup read by hand instead of from the PC.</summary>
        internal void UseSetup(GpuCheckSetup s) { lock (gate) setup = s; }

        // ---- one second of readings ----

        const string FlagPrefix = "Limited by: ";
        const double BytesPerMb = 1048576;
        static readonly Regex ThreadLoad = new Regex(@"^CPU Core #\d+( Thread #\d+)?$", RegexOptions.IgnoreCase);
        static readonly Regex Numbers = new Regex(@"\d+(?:[.,]\d+)?");

        /// <summary>
        /// One sample from one sensor update, from the main card's readings only. Names as the sensor library gives them
        /// ("GPU Core", "GPU Hot Spot", "GPU Package", "GPU Memory Used"), else as NVML does without it ("GPU temperature",
        /// "GPU core clock", and the text rows "GPU load / mem ctrl", "GPU power" and "GPU VRAM used"). Time and the
        /// once-per-check values are left for the caller.
        /// </summary>
        internal static GpuSample ToSample(IList<Reading> readings, string mainGpu)
        {
            var all = (readings ?? new Reading[0]).Where(r => r != null).ToList();
            var gpu = all.Where(r => r.Category == HardwareSnapshot.Gpu && r.Device == mainGpu).ToList();   // only the main card
            return new GpuSample
            {
                Load = Value(gpu, "Load", "GPU Core") ?? InfoNumber(gpu, "GPU load", 0),
                ClockMhz = Value(gpu, "Clock", "GPU Core", "GPU core clock"),
                TempC = Value(gpu, "Temperature", "GPU Core", "GPU temperature"),
                HotSpotC = Value(gpu, "Temperature", "GPU Hot Spot"),
                PowerW = Value(gpu, "Power", "GPU Package", "GPU Power") ?? InfoNumber(gpu, "GPU power", 0),
                VramUsedMb = Mb(gpu, "GPU Memory Used") ?? InfoNumber(gpu, "GPU VRAM used", 0),
                VramTotalMb = Mb(gpu, "GPU Memory Total") ?? InfoNumber(gpu, "GPU VRAM used", 1),
                PcieGen = Int(Value(gpu, "Link", "PCIe gen")),
                PcieLanes = Int(Value(gpu, "Link", "PCIe lanes")),
                Flags = Flags(gpu),
                CpuThread = BusiestThread(all),
            };
        }

        /// <summary>The first reading of this type with one of the names (tried in order) and a real value.</summary>
        static double? Value(List<Reading> list, string type, params string[] names)
        {
            foreach (var n in names)
            {
                var r = list.FirstOrDefault(x => x.Type == type && string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase) && Finite(x.Value));
                if (r != null) return r.Value.Value;
            }
            return null;
        }

        /// <summary>Video memory in MB. The sensor library gives bytes.</summary>
        static double? Mb(List<Reading> list, string name)
        {
            var r = list.FirstOrDefault(x => x.Type == "Data" && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase) && Finite(x.Value));
            if (r == null) return null;
            switch (r.Unit ?? "")
            {
                case "MB": return r.Value.Value;
                case "GB": return r.Value.Value * 1024;
                default: return r.Value.Value / BytesPerMb;   // "bytes"
            }
        }

        /// <summary>
        /// A number from a text row: the second number (index 1) of "9318 / 16376 MB". NVML's rows without the sensor
        /// library are text, and "250,3 W" can carry Windows' decimal comma.
        /// </summary>
        static double? InfoNumber(List<Reading> list, string namePrefix, int index)
        {
            var r = list.FirstOrDefault(x => x.Type == "Info" && x.Name != null && x.Name.StartsWith(namePrefix, StringComparison.OrdinalIgnoreCase));
            if (r == null) return null;
            var m = Numbers.Matches(r.Unit ?? "");
            double v;
            if (index >= m.Count || !double.TryParse(m[index].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return null;
            return v;
        }

        /// <summary>The limit reasons as NVML's bitmask, rebuilt from the 0/1 "Limited by: ..." readings. Null without them.</summary>
        static ulong? Flags(List<Reading> gpu)
        {
            ulong bits = 0;
            bool any = false;
            foreach (var r in gpu)
            {
                if (r.Type != "Flag" || r.Name == null || !r.Name.StartsWith(FlagPrefix, StringComparison.Ordinal) || !Finite(r.Value)) continue;
                string reason = r.Name.Substring(FlagPrefix.Length);
                foreach (var kv in Nvml.LimitReasons)
                {
                    if (!string.Equals(kv.Value, reason, StringComparison.OrdinalIgnoreCase)) continue;
                    any = true;
                    if (r.Value.Value >= 0.5) bits |= kv.Key;
                }
            }
            return any ? bits : (ulong?)null;
        }

        /// <summary>
        /// The busiest CPU thread's load, from the sensor library: "CPU Core Max", else the most of the per-thread loads
        /// ("CPU Core #3", "CPU Core #2 Thread #1"). Null without them; the recorder then asks Windows' counters.
        /// </summary>
        internal static double? BusiestThread(IEnumerable<Reading> all)
        {
            var cpu = all.Where(r => r.Category == HardwareSnapshot.Cpu && r.Type == "Load" && r.Name != null && Finite(r.Value)).ToList();
            var max = cpu.FirstOrDefault(r => string.Equals(r.Name, "CPU Core Max", StringComparison.OrdinalIgnoreCase));
            if (max != null) return Clamp(max.Value.Value);
            var threads = cpu.Where(r => ThreadLoad.IsMatch(r.Name)).ToList();
            return threads.Count > 0 ? Clamp(threads.Max(r => r.Value.Value)) : (double?)null;
        }

        static bool Finite(double? v) { return v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value); }
        static double Clamp(double v) { return Math.Max(0, Math.Min(100, v)); }
        static int? Int(double? v) { return v.HasValue ? (int)Math.Round(v.Value) : (int?)null; }

        /// <summary>"NVIDIA GeForce RTX 4080 SUPER" for the NVML device "GPU - NVIDIA GeForce RTX 4080 SUPER".</summary>
        internal static string CardName(string device)
        {
            string d = (device ?? "").Trim();
            return d.StartsWith("GPU - ", StringComparison.Ordinal) ? d.Substring(6).Trim() : d;
        }

        /// <summary>The note on one line: it's shown as plain text.</summary>
        static string OneLine(string note)
        {
            return Regex.Replace(note ?? "", @"[\r\n\t]+", " ").Trim();
        }
    }

    /// <summary>
    /// What a GPU check reads from the PC once, at the start: the graphics cards Windows lists, their drivers, NVML's card
    /// and the BIOS. <see cref="Apply"/> then gives the main card's values to the recorder at its first update, when the
    /// main card is known; values for another card (NVML reads the first NVIDIA card) are left out.
    /// </summary>
    internal sealed class GpuCheckSetup
    {
        public List<GpuAdapter> Adapters = new List<GpuAdapter>();
        public List<DriverInfo> Drivers = new List<DriverInfo>();
        /// <summary>Null without an NVIDIA card.</summary>
        public NvmlState NvmlCard;
        public string NvmlName = "", NvmlDriver = "";
        public double? NvmlMaxClockMhz;
        public string Bios = "";

        /// <summary>Reads this PC. Never throws: what can't be read stays empty.</summary>
        public static GpuCheckSetup Read()
        {
            var s = new GpuCheckSetup();
            try { s.Adapters = PcieLink.ReadAdapters(); } catch { }
            try
            {
                if (Nvml.Available)
                {
                    s.NvmlCard = Nvml.State();
                    s.NvmlName = Nvml.Name ?? "";
                    s.NvmlDriver = Nvml.Driver ?? "";
                    s.NvmlMaxClockMhz = Nvml.MaxGraphicsClockMhz();
                }
            }
            catch { }
            try
            {
                foreach (var o in SystemInfo.Wmi("SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController"))
                {
                    var g = PcIdentity.GpuFrom(Str(o, "Name"), Str(o, "DriverVersion"), Str(o, "DriverDate"), Str(o, "PNPDeviceID"));
                    if (g != null) s.Drivers.Add(g);
                }
            }
            catch { }
            try { foreach (var o in SystemInfo.Wmi("SELECT SMBIOSBIOSVersion FROM Win32_BIOS")) { s.Bios = PcIdentity.Clean(Str(o, "SMBIOSBIOSVersion")); break; } }
            catch { }
            return s;
        }

        /// <summary>Fills the header and the once-per-check values for the main card <paramref name="gpu"/>. Values set by hand stay.</summary>
        public void Apply(GpuCheckRecorder r, string gpu)
        {
            var info = r.Info;
            int vendor = GpuCheck.VendorOf(gpu);
            var adapter = Pick((Adapters ?? new List<GpuAdapter>()).Where(a => a != null && a.IsCard).ToList(), a => a.Name, a => a.VendorId, gpu, vendor);
            if (adapter != null)
            {
                if (info.VendorId == 0) info.VendorId = adapter.VendorId;
                if (info.DeviceId == 0) info.DeviceId = adapter.DeviceId;
                if (vendor == 0) vendor = adapter.VendorId;
            }

            // NVML reads the first NVIDIA card: its values only count when that's the main card.
            if (NvmlCard != null && SameName(NvmlName, gpu))
            {
                if (info.VendorId == 0) info.VendorId = GpuKinds.Nvidia;
                if (string.IsNullOrEmpty(info.Driver)) info.Driver = NvmlDriver ?? "";
                if (!r.MaxClockMhz.HasValue) r.MaxClockMhz = NvmlMaxClockMhz;
                if (!r.PowerLimitW.HasValue && NvmlCard.EnforcedPowerLimitW > 0) r.PowerLimitW = NvmlCard.EnforcedPowerLimitW;
                // NVML's maximum is already the smaller of card and slot.
                if (!r.PcieMaxGen.HasValue && NvmlCard.MaxLinkGen > 0) r.PcieMaxGen = NvmlCard.MaxLinkGen;
                if (!r.PcieMaxLanes.HasValue && NvmlCard.MaxLinkWidth > 0) r.PcieMaxLanes = NvmlCard.MaxLinkWidth;
            }
            if (adapter != null)
            {
                if (!r.PcieMaxGen.HasValue && adapter.MaxLinkGen > 0) r.PcieMaxGen = adapter.MaxLinkGen;
                if (!r.PcieMaxLanes.HasValue && adapter.MaxLinkWidth > 0) r.PcieMaxLanes = adapter.MaxLinkWidth;
            }

            if (string.IsNullOrEmpty(info.Driver))
            {
                var d = Pick((Drivers ?? new List<DriverInfo>()).Where(x => x != null).ToList(), x => x.Device, x => VendorId(x.Vendor), gpu, vendor);
                if (d != null) info.Driver = d.FriendlyVersion ?? "";
            }
            if (string.IsNullOrEmpty(info.Bios)) info.Bios = Bios ?? "";
        }

        /// <summary>The one with the card's name, else the only one from the card's maker, else null.</summary>
        static T Pick<T>(IList<T> items, Func<T, string> name, Func<T, int> vendorOf, string gpu, int vendor) where T : class
        {
            var byName = items.FirstOrDefault(x => SameName(name(x), gpu));
            if (byName != null) return byName;
            var same = vendor == 0 ? new List<T>() : items.Where(x => vendorOf(x) == vendor).ToList();
            return same.Count == 1 ? same[0] : null;
        }

        /// <summary>The same card name, ignoring case and NVML's "GPU - " prefix.</summary>
        static bool SameName(string a, string b)
        {
            a = GpuCheckRecorder.CardName(a);
            b = GpuCheckRecorder.CardName(b);
            if (a.Length == 0 || b.Length == 0) return false;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        static int VendorId(string vendor)
        {
            switch (vendor ?? "")
            {
                case "NVIDIA": return GpuKinds.Nvidia;
                case "AMD": return GpuKinds.Amd;
                case "Intel": return GpuKinds.Intel;
                default: return 0;
            }
        }

        static string Str(ManagementBaseObject o, string property)
        {
            try { return Convert.ToString(o[property], CultureInfo.InvariantCulture) ?? ""; }
            catch { return ""; }
        }
    }

    /// <summary>
    /// The busiest CPU thread from Windows' per-processor counters ("Processor Information", "% Processor Utility"), for
    /// when the sensor library gives no per-thread load. Reading them costs little; opening them is done at the start.
    /// </summary>
    internal sealed class CpuThreadCounters : IDisposable
    {
        const string Category = "Processor Information";
        readonly List<PerformanceCounter> counters = new List<PerformanceCounter>();

        /// <summary>Opens a counter per logical processor. Never throws; none when Windows can't give them.</summary>
        public static CpuThreadCounters Open()
        {
            var c = new CpuThreadCounters();
            try
            {
                foreach (var name in new PerformanceCounterCategory(Category).GetInstanceNames())
                {
                    if (name.IndexOf("_Total", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var p = Counter("% Processor Utility", name) ?? Counter("% Processor Time", name);   // Utility is newer than Windows 8
                    if (p != null) c.counters.Add(p);
                }
            }
            catch { }
            return c;
        }

        static PerformanceCounter Counter(string counter, string instance)
        {
            PerformanceCounter p = null;
            try
            {
                p = new PerformanceCounter(Category, counter, instance, true);
                p.NextValue();   // the first value is always 0: start the clock now
                return p;
            }
            catch
            {
                if (p != null) p.Dispose();
                return null;
            }
        }

        /// <summary>The busiest thread's load since the last call, 0-100 (Utility goes above 100 with boost). Null without counters.</summary>
        public double? Busiest()
        {
            double? best = null;
            foreach (var p in counters)
            {
                try
                {
                    double v = p.NextValue();
                    if (!double.IsNaN(v)) best = Math.Max(best ?? 0, Math.Max(0, Math.Min(100, v)));
                }
                catch { }
            }
            return best;
        }

        public void Dispose()
        {
            foreach (var p in counters) try { p.Dispose(); } catch { }
            counters.Clear();
        }
    }
}
