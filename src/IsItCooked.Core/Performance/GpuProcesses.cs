// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

namespace IsItCooked
{
    /// <summary>
    /// Which program used the graphics card's 3D engine most during a GPU check, from Windows' "GPU Engine" counters (one
    /// instance per process and engine: "pid_1234_luid_..._engtype_3D"). Each <see cref="Sample"/> adds every program's use
    /// since the one before; <see cref="Top"/> names the leader, such as "cs2.exe". Only reads counters and process names:
    /// no process is opened. Never throws. Safe to use from two threads.
    /// </summary>
    public sealed class GpuProcesses
    {
        const string Category = "GPU Engine", Counter = "Utilization Percentage";

        readonly object gate = new object();
        readonly Func<int, string> nameOf;
        readonly int self;
        readonly Dictionary<int, string> names = new Dictionary<int, string>();
        readonly Dictionary<string, double> totals = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, CounterSample> last;

        public GpuProcesses() : this(NameOf, CurrentPid()) { }

        /// <summary>For tests: how a process ID becomes a name, and which ID is the app itself.</summary>
        internal GpuProcesses(Func<int, string> nameOf, int self)
        {
            this.nameOf = nameOf ?? (pid => null);
            this.self = self;
        }

        /// <summary>
        /// Reads the counters and adds each program's 3D use since the last read. The first read can take seconds (4.5 s on
        /// the test PC), later ones about a millisecond: call it off the sensor thread.
        /// </summary>
        public void Sample()
        {
            Dictionary<string, CounterSample> now;
            try { now = Read(); }
            catch { return; }
            lock (gate)
            {
                if (last != null)
                {
                    var use = new Dictionary<string, double>();
                    foreach (var kv in now)
                    {
                        CounterSample before;
                        if (!Is3D(kv.Key) || !last.TryGetValue(kv.Key, out before)) continue;
                        try { use[kv.Key] = CounterSample.Calculate(before, kv.Value); } catch { }
                    }
                    AddLocked(use);
                }
                last = now;
            }
        }

        /// <summary>Adds one interval's 3D use, in %, per counter instance.</summary>
        internal void Add(IEnumerable<KeyValuePair<string, double>> useByInstance)
        {
            lock (gate) AddLocked(useByInstance);
        }

        void AddLocked(IEnumerable<KeyValuePair<string, double>> useByInstance)
        {
            foreach (var kv in ByProcess(useByInstance))
            {
                if (kv.Value <= 0 || kv.Key == 0 || kv.Key == 4 || kv.Key == self) continue;   // idle, System, this app
                string name;
                if (!names.TryGetValue(kv.Key, out name))
                {
                    try { name = nameOf(kv.Key); } catch { name = null; }
                    names[kv.Key] = name;
                }
                if (string.IsNullOrEmpty(name) || Ignored(name)) continue;
                double sum;
                totals.TryGetValue(name, out sum);
                totals[name] = sum + kv.Value;
            }
        }

        /// <summary>The program with the most 3D use so far: "cs2.exe". Empty when none was seen.</summary>
        public string Top
        {
            get
            {
                lock (gate)
                    return totals.Where(kv => kv.Value > 0).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                        .Select(kv => kv.Key).FirstOrDefault() ?? "";
            }
        }

        /// <summary>
        /// The program whose window is in front: "cs2.exe". Empty when there is none (the lock screen) or it can't be read.
        /// Asks Windows which window has the focus and whose it is; no process is opened. Cheap enough for every second.
        /// </summary>
        public string InFront()
        {
            int pid;
            try
            {
                uint id;
                IntPtr w = Native.GetForegroundWindow();
                if (w == IntPtr.Zero || Native.GetWindowThreadProcessId(w, out id) == 0) return "";
                pid = (int)id;
            }
            catch { return ""; }
            lock (gate)
            {
                string name;
                if (!names.TryGetValue(pid, out name))
                {
                    try { name = nameOf(pid); } catch { name = null; }
                    names[pid] = name;
                }
                return name ?? "";
            }
        }

        /// <summary>The desktop draws all the time; it is never the game.</summary>
        static bool Ignored(string exe) { return string.Equals(exe, "dwm.exe", StringComparison.OrdinalIgnoreCase); }

        /// <summary>3D engine use summed per process ID, from counter instances. Other engines (video, copy) are left out.</summary>
        internal static Dictionary<int, double> ByProcess(IEnumerable<KeyValuePair<string, double>> useByInstance)
        {
            var sums = new Dictionary<int, double>();
            foreach (var kv in useByInstance ?? new KeyValuePair<string, double>[0])
            {
                int pid = Pid(kv.Key);
                if (pid < 0 || !Is3D(kv.Key) || double.IsNaN(kv.Value) || double.IsInfinity(kv.Value)) continue;
                double sum;
                sums.TryGetValue(pid, out sum);
                sums[pid] = sum + Math.Max(0, Math.Min(100, kv.Value));
            }
            return sums;
        }

        /// <summary>1234 for "pid_1234_luid_0x00000000_0x0000D1B7_phys_0_eng_0_engtype_3D"; -1 when it isn't one.</summary>
        internal static int Pid(string instance)
        {
            if (instance == null || !instance.StartsWith("pid_", StringComparison.OrdinalIgnoreCase)) return -1;
            int end = instance.IndexOf('_', 4), pid;
            if (end < 0) end = instance.Length;
            return int.TryParse(instance.Substring(4, end - 4), NumberStyles.None, CultureInfo.InvariantCulture, out pid) ? pid : -1;
        }

        internal static bool Is3D(string instance)
        {
            return instance != null && instance.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Every instance's raw sample, in one read of the category.</summary>
        static Dictionary<string, CounterSample> Read()
        {
            var map = new Dictionary<string, CounterSample>(StringComparer.OrdinalIgnoreCase);
            var data = new PerformanceCounterCategory(Category).ReadCategory();
            var util = data[Counter];
            if (util == null) return map;
            foreach (InstanceData d in util.Values) map[d.InstanceName] = d.Sample;
            return map;
        }

        /// <summary>"cs2.exe" from Windows' process list, without opening the process. Null when it has gone.</summary>
        static string NameOf(int pid)
        {
            try { using (var p = Process.GetProcessById(pid)) return p.ProcessName + ".exe"; }
            catch { return null; }
        }

        static int CurrentPid()
        {
            try { using (var p = Process.GetCurrentProcess()) return p.Id; }
            catch { return -1; }
        }
    }
}
