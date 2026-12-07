// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading;

namespace IsItCooked
{
    /// <summary>
    /// Multi-threaded in-Windows RAM test: own-address, random, inverted random, checkerboard + moving inversions.
    /// Each pattern is written across the whole allocation before it is verified, so data has to survive in DRAM.
    /// </summary>
    public unsafe class MemTest
    {
        public long SizeMB = 4096;
        public int Passes = 3;              // 0 = run until stopped
        public int Threads = Environment.ProcessorCount;
        public Action<string> Log = delegate { };

        public volatile bool Stop, Running;
        public long Errors, BlocksDone, BlocksTotal;
        public int Pass;
        public string Phase = "";
        public DateTime Started;
        public double GBps;

        const long ChunkBytes = 256L << 20;
        const int BlockBytes = 1 << 20;
        const int BlockQwords = BlockBytes / 8;
        readonly List<IntPtr> chunks = new List<IntPtr>();
        long blocks;
        int loggedErrors;

        public static long SuggestedMB()
        {
            var m = Native.Memory();
            long availMB = (long)(m.ullAvailPhys >> 20);
            return Math.Max(512, (availMB - 3072) / 256 * 256);
        }

        public void Run()
        {
            Running = true; Stop = false; Errors = 0; Pass = 0; loggedErrors = 0; Started = DateTime.Now;
            Native.KeepAwake(true);
            try
            {
                Allocate();
                if (blocks == 0) { Log("Could not allocate any memory to test."); return; }
                Log(string.Format("Testing {0:N0} MB with {1} threads ({2} passes).", blocks, Threads, Passes == 0 ? "unlimited" : Passes.ToString()));
                while (!Stop && (Passes == 0 || Pass < Passes))
                {
                    Pass++;
                    DateTime ps = DateTime.Now;
                    long errBefore = Errors;
                    ulong k = (ulong)Pass * 0x9E3779B97F4A7C15UL;
                    passSalt = (ulong)DateTime.Now.Ticks * 0x2545F4914F6CDD1DUL;
                    RunPhase("Own address: write", (p, b) => { for (int i = 0; i < BlockQwords; i++) p[i] = (ulong)(p + i) ^ k; });
                    RunPhase("Own address: verify", (p, b) => { for (int i = 0; i < BlockQwords; i++) if (p[i] != ((ulong)(p + i) ^ k)) Bad("own address", b, i, (ulong)(p + i) ^ k, p[i]); });
                    RunPhase("Random: write", (p, b) => { ulong x = Seed(b, 1); for (int i = 0; i < BlockQwords; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; p[i] = x; } });
                    RunPhase("Random: verify", (p, b) => { ulong x = Seed(b, 1); for (int i = 0; i < BlockQwords; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; if (p[i] != x) Bad("random", b, i, x, p[i]); } });
                    RunPhase("Inverted random: write", (p, b) => { ulong x = Seed(b, 2); for (int i = 0; i < BlockQwords; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; p[i] = ~x; } });
                    RunPhase("Inverted random: verify", (p, b) => { ulong x = Seed(b, 2); for (int i = 0; i < BlockQwords; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; if (p[i] != ~x) Bad("inverted random", b, i, ~x, p[i]); } });
                    RunPhase("Checkerboard: write", (p, b) => { ulong a = Checker(b); for (int i = 0; i < BlockQwords; i++) p[i] = (i & 1) == 0 ? a : ~a; });
                    RunPhase("Moving inversions: up", (p, b) => { ulong a = Checker(b); for (int i = 0; i < BlockQwords; i++) { ulong e = (i & 1) == 0 ? a : ~a; if (p[i] != e) Bad("moving inv up", b, i, e, p[i]); p[i] = ~e; } });
                    RunPhase("Moving inversions: down", (p, b) => { ulong a = Checker(b); for (int i = BlockQwords - 1; i >= 0; i--) { ulong e = (i & 1) == 0 ? ~a : a; if (p[i] != e) Bad("moving inv down", b, i, e, p[i]); p[i] = ~e; } });
                    RunPhase("Moving inversions: final", (p, b) => { ulong a = Checker(b); for (int i = 0; i < BlockQwords; i++) { ulong e = (i & 1) == 0 ? a : ~a; if (p[i] != e) Bad("moving inv final", b, i, e, p[i]); } });
                    if (Stop) break;
                    double secs = (DateTime.Now - ps).TotalSeconds;
                    GBps = blocks * 10.0 / 1024.0 / Math.Max(secs, 0.001);
                    Log(string.Format("Pass {0} finished in {1:0.0} s ({2:0.0} GB/s effective): {3}", Pass, secs, GBps, Errors > errBefore ? (Errors - errBefore) + " ERRORS" : "no errors"));
                }
            }
            catch (Exception ex) { Log("Memory test aborted: " + ex.Message); }
            finally
            {
                Free();
                Native.KeepAwake(false);
                var whea = CpuTest.WheaSince(Started);
                foreach (var w in whea) Log("WHEA during test: " + w);
                Log(string.Format("Memory test finished after {0:hh\\:mm\\:ss}, {1}: {2}. {3}", DateTime.Now - Started, Dates.Count(Pass, "pass", "passes"),
                    Dates.Count((int)Math.Min(Errors, int.MaxValue), "error"),
                    Errors == 0 && whea.Count == 0 ? "PASS" : "FAIL - RAM/memory controller is not stable at these settings"));
                Running = false; Phase = "Done";
            }
        }

        // Seeds must be identical between write and verify within a pass; the salt changes every pass.
        ulong passSalt;
        ulong Seed(long block, int pattern) { ulong s = ((ulong)block + 1) * 0xD1B54A32D192ED03UL ^ (ulong)pattern * 0x8CB92BA72F3D8DD7UL ^ passSalt; return s == 0 ? 1 : s; }

        static ulong Checker(long block) { return (block & 1) == 0 ? 0x5555555555555555UL : 0xAAAAAAAAAAAAAAAAUL; }

        unsafe delegate void BlockWork(ulong* p, long block);

        unsafe void RunPhase(string name, BlockWork work)
        {
            if (Stop) return;
            Phase = "Pass " + Pass + " - " + name;
            long next = -1;
            BlocksDone = 0; BlocksTotal = blocks;
            var ts = new List<Thread>();
            for (int t = 0; t < Threads; t++)
            {
                var th = new Thread(() =>
                {
                    long b;
                    while (!Stop && (b = Interlocked.Increment(ref next)) < blocks)
                    {
                        ulong* p = (ulong*)((byte*)chunks[(int)(b * BlockBytes / ChunkBytes)] + (b * BlockBytes % ChunkBytes));
                        work(p, b);
                        Interlocked.Increment(ref BlocksDone);
                    }
                });
                th.IsBackground = true; th.Priority = ThreadPriority.BelowNormal; th.Start(); ts.Add(th);
            }
            foreach (var th in ts) th.Join();
        }

        void Bad(string pattern, long block, int index, ulong expected, ulong actual)
        {
            Interlocked.Increment(ref Errors);
            if (Interlocked.Increment(ref loggedErrors) <= 40)
            {
                ulong diff = expected ^ actual; int bits = 0;
                for (ulong d = diff; d != 0; d &= d - 1) bits++;
                Log(string.Format("ERROR pass {0} [{1}] at {2:N0} MB + 0x{3:X}: expected {4:X16} got {5:X16} ({6} flipped, mask {7:X16})",
                    Pass, pattern, block, index * 8, expected, actual, Dates.Count(bits, "bit"), diff));
            }
        }

        void Allocate()
        {
            long want = SizeMB << 20;
            bool wsOk = Native.SetProcessWorkingSetSizeEx(Native.GetCurrentProcess(), new UIntPtr((ulong)(want + (512L << 20))), new UIntPtr((ulong)(want + (1L << 30))), 0);
            int locked = 0;
            for (long got = 0; got < want; got += ChunkBytes)
            {
                IntPtr p = Native.VirtualAlloc(IntPtr.Zero, new UIntPtr((ulong)ChunkBytes), Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
                if (p == IntPtr.Zero) { Log("Allocation stopped at " + (got >> 20) + " MB (not enough free memory)."); break; }
                if (wsOk && Native.VirtualLock(p, new UIntPtr((ulong)ChunkBytes))) locked++;
                chunks.Add(p);
            }
            blocks = chunks.Count * (ChunkBytes / BlockBytes);
            Log(locked == chunks.Count && locked > 0 ? "All test memory is locked in RAM (cannot be paged out)." : "Note: " + (chunks.Count - locked) + " of " + chunks.Count + " chunks could not be locked in RAM; results are still valid while RAM is not under pressure.");
            passSalt = (ulong)DateTime.Now.Ticks;
        }

        void Free()
        {
            foreach (var p in chunks) Native.VirtualFree(p, UIntPtr.Zero, Native.MEM_RELEASE);
            chunks.Clear();
            Native.SetProcessWorkingSetSizeEx(Native.GetCurrentProcess(), new UIntPtr(ulong.MaxValue), new UIntPtr(ulong.MaxValue), 0);
        }
    }
}
