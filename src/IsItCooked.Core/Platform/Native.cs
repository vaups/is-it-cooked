// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace IsItCooked
{
    public static class Native
    {
        public const uint MEM_COMMIT = 0x1000, MEM_RESERVE = 0x2000, MEM_RELEASE = 0x8000, PAGE_READWRITE = 0x04;
        public const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        public const uint FILE_FLAG_NO_BUFFERING = 0x20000000, FILE_FLAG_WRITE_THROUGH = 0x80000000, FILE_FLAG_SEQUENTIAL_SCAN = 0x08000000;
        public const uint CREATE_ALWAYS = 2, OPEN_EXISTING = 3;

        [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr VirtualAlloc(IntPtr addr, UIntPtr size, uint type, uint protect);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool VirtualFree(IntPtr addr, UIntPtr size, uint freeType);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool VirtualLock(IntPtr addr, UIntPtr size);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool SetProcessWorkingSetSizeEx(IntPtr proc, UIntPtr min, UIntPtr max, uint flags);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentThread();
        [DllImport("kernel32.dll", SetLastError = true)] public static extern UIntPtr SetThreadAffinityMask(IntPtr thread, UIntPtr mask);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GetLogicalProcessorInformation(IntPtr buffer, ref uint length);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern uint SetThreadExecutionState(uint flags);

        [StructLayout(LayoutKind.Sequential)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength = 64; public uint dwMemoryLoad;
            public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
        }
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX buf);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disposition, uint flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern unsafe bool WriteFile(SafeFileHandle h, byte* buf, uint len, out uint done, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern unsafe bool ReadFile(SafeFileHandle h, byte* buf, uint len, out uint done, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)] public static extern bool FlushFileBuffers(SafeFileHandle h);

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

        public static MEMORYSTATUSEX Memory()
        {
            var m = new MEMORYSTATUSEX();
            GlobalMemoryStatusEx(m);
            return m;
        }

        /// <summary>Physical cores -> logical processor numbers (SMT siblings grouped).</summary>
        public static List<int[]> PhysicalCores()
        {
            var cores = new List<int[]>();
            uint len = 0;
            GetLogicalProcessorInformation(IntPtr.Zero, ref len);
            if (len == 0) return cores;
            IntPtr buf = Marshal.AllocHGlobal((int)len);
            try
            {
                if (!GetLogicalProcessorInformation(buf, ref len)) return cores;
                int entry = 32; // sizeof(SYSTEM_LOGICAL_PROCESSOR_INFORMATION) on x64
                for (int off = 0; off + entry <= len; off += entry)
                {
                    long mask = Marshal.ReadInt64(buf, off);
                    int rel = Marshal.ReadInt32(buf, off + 8);
                    if (rel != 0) continue; // RelationProcessorCore
                    var lps = new List<int>();
                    for (int b = 0; b < 64; b++) if ((mask & (1L << b)) != 0) lps.Add(b);
                    cores.Add(lps.ToArray());
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            cores.Sort((a, b) => a[0].CompareTo(b[0]));
            return cores;
        }

        public static void KeepAwake(bool on)
        {
            // ES_CONTINUOUS | ES_SYSTEM_REQUIRED while a test runs
            SetThreadExecutionState(on ? 0x80000001u : 0x80000000u);
        }
    }

    /// <summary>NVIDIA NVML (nvml.dll ships with the GeForce driver).</summary>
    public static class Nvml
    {
        const string DLL = "nvml.dll";
        [DllImport(DLL)] static extern int nvmlInit_v2();
        [DllImport(DLL)] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport(DLL)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
        [DllImport(DLL)] static extern int nvmlDeviceGetName(IntPtr dev, StringBuilder name, uint len);
        [DllImport(DLL)] static extern int nvmlSystemGetDriverVersion(StringBuilder ver, uint len);
        [DllImport(DLL)] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint t);
        [DllImport(DLL)] static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint mw);
        [DllImport(DLL)] static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr dev, out uint mw);
        [DllImport(DLL)] static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);
        [DllImport(DLL)] static extern int nvmlDeviceGetMaxClockInfo(IntPtr dev, int type, out uint mhz);
        [StructLayout(LayoutKind.Sequential)] struct Util { public uint gpu; public uint mem; }
        [DllImport(DLL)] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out Util u);
        [DllImport(DLL)] static extern int nvmlDeviceGetFanSpeed(IntPtr dev, out uint pct);
        [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong total, free, used; }
        [DllImport(DLL)] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out Mem m);
        [DllImport(DLL)] static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr dev, out ulong r);
        [DllImport(DLL)] static extern int nvmlDeviceGetCurrPcieLinkGeneration(IntPtr dev, out uint g);
        [DllImport(DLL)] static extern int nvmlDeviceGetCurrPcieLinkWidth(IntPtr dev, out uint w);
        // "Possible with this device and system": a x16 card in a slot wired x4 reports 4.
        [DllImport(DLL)] static extern int nvmlDeviceGetMaxPcieLinkGeneration(IntPtr dev, out uint g);
        [DllImport(DLL)] static extern int nvmlDeviceGetMaxPcieLinkWidth(IntPtr dev, out uint w);
        [DllImport(DLL)] static extern int nvmlDeviceGetPowerManagementLimit(IntPtr dev, out uint mw);
        [DllImport(DLL)] static extern int nvmlDeviceGetPowerManagementDefaultLimit(IntPtr dev, out uint mw);
        [DllImport(DLL)] static extern int nvmlDeviceGetPciInfo_v3(IntPtr dev, byte[] info);
        [DllImport(DLL)] static extern int nvmlDeviceGetPerformanceState(IntPtr dev, out int p);

        static bool inited, failed;
        static readonly object gate = new object();
        static IntPtr dev;
        public static string Name = "", Driver = "";

        public static bool Available
        {
            get
            {
                lock (gate)   // the sensor thread and a scan can ask at the same time
                {
                    if (inited) return true;
                    if (failed) return false;
                    try
                    {
                        uint n;
                        if (nvmlInit_v2() != 0 || nvmlDeviceGetCount_v2(out n) != 0 || n == 0 || nvmlDeviceGetHandleByIndex_v2(0, out dev) != 0) { failed = true; return false; }
                        var sb = new StringBuilder(96);
                        if (nvmlDeviceGetName(dev, sb, 96) == 0) Name = sb.ToString();
                        sb = new StringBuilder(96);
                        if (nvmlSystemGetDriverVersion(sb, 96) == 0) Driver = sb.ToString();
                        inited = true;
                        return true;
                    }
                    catch { failed = true; return false; }
                }
            }
        }

        /// <summary>
        /// The numbers behind the GPU tab's "PCIe link" and "Limited by" rows and the GPU quick checks. Null without an NVIDIA
        /// card. Each value is read on its own, so an old driver that lacks one call still gives the rest.
        /// </summary>
        public static NvmlState State()
        {
            if (!Available) return null;
            var s = new NvmlState();
            Try(() => { uint v; if (nvmlDeviceGetCurrPcieLinkGeneration(dev, out v) == 0) s.LinkGen = (int)v; });
            Try(() => { uint v; if (nvmlDeviceGetCurrPcieLinkWidth(dev, out v) == 0) s.LinkWidth = (int)v; });
            Try(() => { uint v; if (nvmlDeviceGetMaxPcieLinkGeneration(dev, out v) == 0) s.MaxLinkGen = (int)v; });
            Try(() => { uint v; if (nvmlDeviceGetMaxPcieLinkWidth(dev, out v) == 0) s.MaxLinkWidth = (int)v; });
            Try(() => { ulong r; if (nvmlDeviceGetCurrentClocksThrottleReasons(dev, out r) == 0) s.Reasons = r; });
            Try(() => { Util u; if (nvmlDeviceGetUtilizationRates(dev, out u) == 0) s.Load = u.gpu; });
            Try(() => { uint v; if (nvmlDeviceGetPowerManagementLimit(dev, out v) == 0) s.PowerLimitW = v / 1000.0; });
            Try(() => { uint v; if (nvmlDeviceGetEnforcedPowerLimit(dev, out v) == 0) s.EnforcedPowerLimitW = v / 1000.0; });
            Try(() => { uint v; if (nvmlDeviceGetPowerManagementDefaultLimit(dev, out v) == 0) s.DefaultPowerLimitW = v / 1000.0; });
            Try(() =>
            {
                var info = new byte[128];   // nvmlPciInfo_t: busIdLegacy[16], domain, bus, ...
                if (nvmlDeviceGetPciInfo_v3(dev, info) == 0) s.Bus = (int)BitConverter.ToUInt32(info, 20);
            });
            return s;
        }

        static void Try(Action a) { try { a(); } catch { } }

        /// <summary>
        /// The highest graphics clock NVML allows, in MHz, or null. Information only: it is far above what cards reach
        /// (3,105 MHz on a 4080 SUPER that boosts to about 2,800). Read once per GPU check.
        /// </summary>
        public static double? MaxGraphicsClockMhz()
        {
            if (!Available) return null;
            try { uint v; return nvmlDeviceGetMaxClockInfo(dev, 0, out v) == 0 && v > 0 ? v : (double?)null; }   // 0 = NVML_CLOCK_GRAPHICS
            catch { return null; }
        }

        /// <summary>NVML's clock limit reasons, in the words the GPU tab uses. Each also gets a 0/1 column in the CSV recording.</summary>
        public static readonly KeyValuePair<ulong, string>[] LimitReasons =
        {
            new KeyValuePair<ulong, string>(0x1, "Idle"),
            new KeyValuePair<ulong, string>(0x2, "Clock setting"),
            new KeyValuePair<ulong, string>(0x4, "Power limit"),
            new KeyValuePair<ulong, string>(0x8, "Hardware slowdown"),
            new KeyValuePair<ulong, string>(0x10, "Sync boost"),
            new KeyValuePair<ulong, string>(0x20, "Temperature"),
            new KeyValuePair<ulong, string>(0x40, "Overheating"),
            new KeyValuePair<ulong, string>(0x80, "Power brake"),
            new KeyValuePair<ulong, string>(0x100, "Display clock"),
            new KeyValuePair<ulong, string>(0x200, "Board limit"),
            new KeyValuePair<ulong, string>(0x400, "Reliability"),   // newer drivers; the usual one at full load
        };

        /// <summary>"None", "Idle", "Power limit, Temperature".</summary>
        public static string LimitText(ulong x)
        {
            if (x == 0) return "None";
            var s = new List<string>();
            foreach (var r in LimitReasons)
            {
                if ((x & r.Key) == 0) continue;
                if (r.Key == 0x8 && (x & 0xC0) != 0) continue;   // hardware slowdown is also set for overheating and power brake
                s.Add(r.Value);
            }
            return s.Count == 0 ? "Other" : string.Join(", ", s.ToArray());
        }

        /// <summary>The "Idle" limit reason: the card has dropped its clocks and its PCIe speed to save power.</summary>
        public const ulong IdleReason = 0x1;

        /// <summary>
        /// "Gen4 x16"; below the maximum: "Gen1 x16 (max Gen4)", "Gen4 x8 (max x16)". At idle every NVIDIA card drops to Gen1,
        /// so a lower speed then reads "Gen1 x16 (idle)"; fewer lanes is a real fault and still shows: "Gen1 x8 (idle, max x16)".
        /// </summary>
        public static string LinkText(int gen, int width, int maxGen, int maxWidth, bool idle = false)
        {
            var notes = new List<string>();
            var max = new List<string>();
            if (maxGen > gen) { if (idle) notes.Add("idle"); else max.Add("Gen" + maxGen); }
            if (maxWidth > width) max.Add("x" + maxWidth);
            if (max.Count > 0) notes.Add("max " + string.Join(" ", max.ToArray()));
            return "Gen" + gen + " x" + width + (notes.Count > 0 ? " (" + string.Join(", ", notes.ToArray()) + ")" : "");
        }

        public static List<KeyValuePair<string, string>> Read()
        {
            var r = new List<KeyValuePair<string, string>>();
            if (!Available) return r;
            uint v; int p;
            if (nvmlDeviceGetTemperature(dev, 0, out v) == 0) r.Add(KV("GPU temperature", v + " °C"));
            if (nvmlDeviceGetPowerUsage(dev, out v) == 0)
            {
                uint lim; string ls = nvmlDeviceGetEnforcedPowerLimit(dev, out lim) == 0 ? " / " + (lim / 1000) + " W limit" : "";
                r.Add(KV("GPU power", (v / 1000.0).ToString("0.0") + " W" + ls));
            }
            if (nvmlDeviceGetClockInfo(dev, 0, out v) == 0) r.Add(KV("GPU core clock", v + " MHz"));
            if (nvmlDeviceGetClockInfo(dev, 2, out v) == 0) r.Add(KV("GPU memory clock", v + " MHz"));
            Util u; if (nvmlDeviceGetUtilizationRates(dev, out u) == 0) r.Add(KV("GPU load / mem ctrl", u.gpu + " % / " + u.mem + " %"));
            if (nvmlDeviceGetFanSpeed(dev, out v) == 0) r.Add(KV("GPU fan", v + " %"));
            Mem m; if (nvmlDeviceGetMemoryInfo(dev, out m) == 0) r.Add(KV("GPU VRAM used", (m.used >> 20) + " / " + (m.total >> 20) + " MB"));
            if (nvmlDeviceGetPerformanceState(dev, out p) == 0) r.Add(KV("GPU P-state", "P" + p));
            // PCIe link and limit reasons come from State(): HwMonitor shows them always, not only without the sensor library.
            return r;
        }

        static KeyValuePair<string, string> KV(string k, string v) { return new KeyValuePair<string, string>(k, v); }
    }

    /// <summary>One read of NVML for the first NVIDIA card. 0, null or -1: the driver didn't say.</summary>
    public class NvmlState
    {
        /// <summary>The live PCIe link. Generation drops to 1 at idle; the lane count should stay at its maximum.</summary>
        public int LinkGen, LinkWidth;
        /// <summary>The most this card can use in this slot (NVML counts a slot wired x4 as 4).</summary>
        public int MaxLinkGen, MaxLinkWidth;
        /// <summary>Clock limit reasons bitmask; see <see cref="Nvml.LimitReasons"/>.</summary>
        public ulong? Reasons;
        /// <summary>GPU load in %.</summary>
        public double? Load;
        /// <summary>Power limit set by the user or a tuning app, the one in force, and the card's default, in W.</summary>
        public double PowerLimitW, EnforcedPowerLimitW, DefaultPowerLimitW;
        /// <summary>PCI bus number, to match the card with Windows' device list.</summary>
        public int Bus = -1;
    }
}
