// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Linq;
using System.Threading;

namespace IsItCooked
{
    /// <summary>
    /// CPU stability test. Every work unit is deterministic (integer hashing over an L2/L3-sized buffer plus
    /// chaotic floating-point chains), so any result that differs from the reference means the core computed wrong.
    /// "Core cycler" mode loads one core at a time at max boost - the classic way to catch Curve Optimizer/PBO instability.
    /// </summary>
    public class CpuTest
    {
        public int Threads = Environment.ProcessorCount;
        public bool CycleCores;
        public int SecondsPerCore = 60;
        public int DurationSeconds = 600;
        public Action<string> Log = delegate { };

        public volatile bool Stop;
        public volatile bool Running;
        public long Iterations, Errors;
        public string Phase = "";
        public DateTime Started;
        public List<int[]> Cores;
        public int[] CoreErrors;
        public double[] CoreMaxMHz;

        const int Seeds = 16;
        const int BufLen = 1 << 18; // 2 MB of ulongs per thread
        ulong[] golden = new ulong[Seeds];

        public static unsafe ulong Unit(int seed, ulong* buf)
        {
            ulong x = 0x9E3779B97F4A7C15UL * (ulong)(seed + 1);
            for (int i = 0; i < BufLen; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; buf[i] = x; }
            ulong acc = (ulong)seed;
            ulong mask = BufLen - 1;
            for (int pass = 0; pass < 3; pass++)
                for (int i = 0; i < BufLen; i++)
                {
                    ulong v = buf[i];
                    ulong w = buf[v & mask];
                    acc += (v * 0xBF58476D1CE4E5B9UL) ^ ((w >> 17) | (w << 47));
                    buf[i] = v ^ acc;
                }
            double a = 0.1 + (seed & 31) * 0.02, b = 0.21, c = 0.33, d = 0.47;
            for (int i = 0; i < 1500000; i++)
            {
                a = 3.99 * a * (1.0 - a);
                b = 3.98 * b * (1.0 - b);
                c = 3.97 * c * (1.0 - c);
                d = 3.96 * d * (1.0 - d);
                if ((i & 1023) == 0) { a = Math.Sqrt(a); b = b / (1.0 + c); }
            }
            acc ^= (ulong)BitConverter.DoubleToInt64Bits(a + b * 3 + c * 5 + d * 7);
            acc ^= buf[seed * 977 & (int)mask];
            return acc;
        }

        unsafe ulong[] Reference()
        {
            var r = new ulong[Seeds];
            fixed (ulong* p = new ulong[BufLen]) for (int s = 0; s < Seeds; s++) r[s] = Unit(s, p);
            return r;
        }

        public void Run()
        {
            Running = true; Stop = false; Iterations = 0; Errors = 0; Started = DateTime.Now;
            Native.KeepAwake(true);
            try
            {
                Cores = Native.PhysicalCores();
                if (Cores.Count == 0) for (int i = 0; i < Environment.ProcessorCount; i++) Cores.Add(new[] { i });
                CoreErrors = new int[Cores.Count];
                CoreMaxMHz = new double[Cores.Count];
                Phase = "Preparing";
                ulong[] r1 = null, r2 = null;
                var t1 = new Thread(() => { Pin(Cores[0][0]); r1 = Reference(); });
                var t2 = new Thread(() => { Pin(Cores[Cores.Count - 1][0]); r2 = Reference(); });
                t1.Start(); t2.Start(); t1.Join(); t2.Join();
                if (!r1.SequenceEqual(r2))
                {
                    Errors++;
                    Log("ERROR: two cores disagreed while computing the reference results - CPU is unstable even at light load.");
                }
                golden = r1;
                Log(string.Format("CPU test started: {0}, {1} physical cores / {2} threads.", CycleCores ? "core cycler, " + SecondsPerCore + " s per core" : "all cores, " + Threads + " threads", Cores.Count, Environment.ProcessorCount));
                if (CycleCores) RunCycler(); else RunAllCores();
            }
            catch (Exception ex) { Log("Test aborted: " + ex.Message); Errors++; }
            finally
            {
                Native.KeepAwake(false);
                var whea = WheaSince(Started);
                if (whea.Count > 0) { Log("WARNING: " + Dates.Count(whea.Count, "WHEA hardware error") + " logged during the test:"); foreach (var w in whea) Log("  " + w); }
                else Log("No WHEA hardware errors were logged during the test.");
                Log(string.Format("Finished after {0:hh\\:mm\\:ss}: {1:N0} work units, {2}. {3}", DateTime.Now - Started, Iterations, Dates.Count((int)Math.Min(Errors, int.MaxValue), "computation error"),
                    Errors == 0 && whea.Count == 0 ? "PASS" : "FAIL - this CPU/RAM configuration is not stable"));
                Running = false; Phase = "Done";
            }
        }

        void RunAllCores()
        {
            var lps = Cores.SelectMany(c => c).OrderBy(x => x).Take(Threads).ToList();
            Phase = "All cores";
            var threads = lps.Select(lp => new Thread(() => Worker(lp, Cores.FindIndex(c => c.Contains(lp)), DateTime.Now.AddSeconds(DurationSeconds)))).ToList();
            foreach (var t in threads) { t.Priority = ThreadPriority.BelowNormal; t.IsBackground = true; t.Start(); }
            foreach (var t in threads) t.Join();
        }

        void RunCycler()
        {
            DateTime end = DateTime.Now.AddSeconds(DurationSeconds);
            int round = 0;
            while (!Stop && DateTime.Now < end)
            {
                round++;
                for (int c = 0; c < Cores.Count && !Stop && DateTime.Now < end; c++)
                {
                    int lp = Cores[c][0];
                    Phase = string.Format("Round {0}: core {1} (CPU {2})", round, c, lp);
                    long before = CoreErrors[c];
                    var t = new Thread(() => Worker(lp, c, DateTime.Now.AddSeconds(SecondsPerCore)));
                    t.IsBackground = true; t.Start(); t.Join();
                    Log(string.Format("Round {0} core {1}: {2}  max ~{3:N0} MHz", round, c, CoreErrors[c] > before ? "ERRORS: " + (CoreErrors[c] - before) : "ok", CoreMaxMHz[c]));
                }
            }
        }

        unsafe void Worker(int lp, int coreIndex, DateTime until)
        {
            Pin(lp);
            var clock = new CpuClock(lp);
            var buf = new ulong[BufLen];
            fixed (ulong* p = buf)
            {
                int s = lp % Seeds;
                while (!Stop && DateTime.Now < until)
                {
                    ulong v = Unit(s, p);
                    Interlocked.Increment(ref Iterations);
                    if (v != golden[s])
                    {
                        Interlocked.Increment(ref Errors);
                        if (coreIndex >= 0) Interlocked.Increment(ref CoreErrors[coreIndex]);
                        Log(string.Format("ERROR on core {0} (CPU {1}) at {2:HH:mm:ss}: unit {3} returned {4:X16}, expected {5:X16}", coreIndex, lp, DateTime.Now, s, v, golden[s]));
                    }
                    s = (s + 1) % Seeds;
                    double mhz = clock.Sample();
                    if (coreIndex >= 0 && mhz > CoreMaxMHz[coreIndex]) CoreMaxMHz[coreIndex] = mhz;
                }
            }
            clock.Dispose();
        }

        static void Pin(int lp)
        {
            Thread.BeginThreadAffinity();
            Native.SetThreadAffinityMask(Native.GetCurrentThread(), new UIntPtr(1UL << lp));
        }

        public static List<string> WheaSince(DateTime since)
        {
            var r = new List<string>();
            try
            {
                string q = "*[System[Provider[@Name='Microsoft-Windows-WHEA-Logger'] and TimeCreated[@SystemTime>='" + since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ") + "']]]";
                using (var rd = new EventLogReader(new EventLogQuery("System", PathType.LogName, q)))
                {
                    EventRecord e;
                    while ((e = rd.ReadEvent()) != null)
                        using (e) { string m = ""; try { m = e.FormatDescription(); } catch { } r.Add(e.TimeCreated + " id " + e.Id + ": " + (m ?? "").Split('\n')[0].Trim()); }
                }
            }
            catch { }
            return r;
        }
    }
}
