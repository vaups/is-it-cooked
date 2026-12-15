// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;

namespace IsItCooked
{
    /// <summary>Names and plain-English hints for common Windows stop codes / live-dump codes.</summary>
    public static class BugChecks
    {
        static readonly Dictionary<uint, string> names = new Dictionary<uint, string>
        {
            {0x0A, "IRQL_NOT_LESS_OR_EQUAL"}, {0x19, "BAD_POOL_HEADER"}, {0x1A, "MEMORY_MANAGEMENT"},
            {0x1E, "KMODE_EXCEPTION_NOT_HANDLED"}, {0x24, "NTFS_FILE_SYSTEM"}, {0x3B, "SYSTEM_SERVICE_EXCEPTION"},
            {0x3D, "INTERRUPT_EXCEPTION_NOT_HANDLED"}, {0x4E, "PFN_LIST_CORRUPT"}, {0x50, "PAGE_FAULT_IN_NONPAGED_AREA"},
            {0x7A, "KERNEL_DATA_INPAGE_ERROR"}, {0x7B, "INACCESSIBLE_BOOT_DEVICE"}, {0x7E, "SYSTEM_THREAD_EXCEPTION_NOT_HANDLED"},
            {0x7F, "UNEXPECTED_KERNEL_MODE_TRAP"}, {0x8E, "KERNEL_MODE_EXCEPTION_NOT_HANDLED"}, {0x9F, "DRIVER_POWER_STATE_FAILURE"},
            {0xA0, "INTERNAL_POWER_ERROR"}, {0xBE, "ATTEMPTED_WRITE_TO_READONLY_MEMORY"}, {0xC2, "BAD_POOL_CALLER"}, {0xC5, "DRIVER_CORRUPTED_EXPOOL"},
            {0xD1, "DRIVER_IRQL_NOT_LESS_OR_EQUAL"}, {0xEF, "CRITICAL_PROCESS_DIED"}, {0xF4, "CRITICAL_OBJECT_TERMINATION"},
            {0xFC, "ATTEMPTED_EXECUTE_OF_NOEXECUTE_MEMORY"}, {0x101, "CLOCK_WATCHDOG_TIMEOUT"}, {0x109, "CRITICAL_STRUCTURE_CORRUPTION"},
            {0x113, "VIDEO_DXGKRNL_FATAL_ERROR"}, {0x116, "VIDEO_TDR_FAILURE"}, {0x117, "VIDEO_TDR_TIMEOUT_DETECTED"},
            {0x119, "VIDEO_SCHEDULER_INTERNAL_ERROR"}, {0x124, "WHEA_UNCORRECTABLE_ERROR"}, {0x12B, "FAULTY_HARDWARE_CORRUPTED_PAGE"},
            {0x133, "DPC_WATCHDOG_VIOLATION"}, {0x139, "KERNEL_SECURITY_CHECK_FAILURE"}, {0x13A, "KERNEL_MODE_HEAP_CORRUPTION"},
            {0x141, "VIDEO_ENGINE_TIMEOUT_DETECTED"}, {0x144, "BUGCODE_USB3_DRIVER"}, {0x154, "UNEXPECTED_STORE_EXCEPTION"},
            {0x18B, "SECURE_KERNEL_ERROR"}, {0x193, "VIDEO_DXGKRNL_LIVEDUMP"}, {0x1A8, "DXGKRNL_BLACK_SCREEN_LIVEDUMP"}, {0x1B0, "VIDEO_MINIPORT_FAILED_LIVEDUMP"},
            {0x1B8, "VIDEO_MINIPORT_BLACK_SCREEN_LIVEDUMP"}, {0x1C8, "MANUALLY_INITIATED_POWER_BUTTON_HOLD"},
            {0x20001, "HYPERVISOR_ERROR"}, {0xC000021A, "STATUS_SYSTEM_PROCESS_TERMINATED"}
        };

        static readonly Dictionary<uint, string> hints = new Dictionary<uint, string>
        {
            {0x0A, "A driver touched memory at too high an IRQL - usually a bad driver, sometimes unstable RAM."},
            {0x1A, "Memory manager found corrupted state - very often unstable/faulty RAM (EXPO/OC) or a bad driver."},
            {0x1E, "A kernel-mode exception nobody handled - check the faulting driver; random modules each time point to RAM/CPU instability."},
            {0x3B, "Exception while running a system call - often a driver (GPU/anti-cheat/RGB) or unstable hardware."},
            {0x50, "Invalid memory referenced - bad driver or failing/unstable RAM."},
            {0x7A, "Could not read kernel data from disk - storage/cable/SSD problem."},
            {0x7E, "A system thread raised an exception nobody caught; the faulting driver is the prime suspect (unless crashes jump between drivers, which suggests RAM/CPU instability)."},
            {0x9F, "A driver hung during a sleep/wake/power transition."},
            {0xBE, "Something tried to write to read-only kernel memory - usually a driver bug, sometimes RAM."},
            {0xD1, "A driver accessed paged/invalid memory at high IRQL - classic driver bug, sometimes RAM."},
            {0xEF, "A critical Windows process died - storage, file corruption, or instability."},
            {0x101, "A CPU core stopped responding - commonly CPU undervolt/Curve Optimizer or PBO instability."},
            {0x109, "Kernel code/data was modified - bad driver or failing RAM."},
            {0x116, "GPU driver did not recover from a timeout - GPU driver, GPU overclock/undervolt, power delivery or PCIe."},
            {0x117, "GPU timed out and the driver was reset (recovered)."},
            {0x119, "GPU scheduler error - GPU driver or GPU hardware."},
            {0x124, "Hardware reported a fatal error (CPU/cache/memory controller/PCIe) - almost always hardware or overclock instability."},
            {0x133, "A driver ran too long at DPC level - storage, network, GPU or audio drivers are common culprits."},
            {0x139, "Kernel detected a corrupted data structure - driver bug or RAM."},
            {0x141, "Live dump: GPU engine hung and Windows reset it (TDR). Not a crash by itself."},
            {0x193, "Live dump taken by the DirectX kernel because the display driver misbehaved. Not a crash by itself."},
            {0x1B0, "Live dump: the display driver failed. Not a crash by itself."},
            {0x1A8, "Live dump taken by the display watchdog during a black screen. Not a crash by itself."},
            {0x1B8, "Live dump captured during a black-screen event (e.g. power-button hold). Not a crash by itself."}
        };

        /// <summary>Every code with a name, and every code with a hint (used by the tests to keep the two tables in step).</summary>
        internal static IEnumerable<uint> NamedCodes { get { return names.Keys; } }
        internal static IEnumerable<uint> HintedCodes { get { return hints.Keys; } }

        public static string Name(uint code)
        {
            string n;
            if (names.TryGetValue(code, out n)) return n;
            if (names.TryGetValue(code & 0x0FFFFFFF, out n)) return n;
            return "(unknown code)";
        }

        public static string Hint(uint code)
        {
            string h;
            if (hints.TryGetValue(code, out h)) return h;
            if (hints.TryGetValue(code & 0x0FFFFFFF, out h)) return h;
            return null;
        }

        /// <summary>
        /// Live dumps of a GPU that hung and was reset (TDR): these count as GPU crashes. Any other live dump is a warning:
        /// Windows noticed a fault and carried on (0x193), often with nothing to see on screen.
        /// </summary>
        public static bool IsGpuHang(uint code) { return code == 0x141 || code == 0x117; }

        static readonly uint[] GpuCodes = { 0x113, 0x116, 0x117, 0x119, 0x141, 0x193, 0x1A8, 0x1B0, 0x1B8 };
        static readonly uint[] MemoryCodes = { 0x19, 0x1A, 0x4E, 0x50, 0xC2, 0x109, 0x12B, 0x139, 0x13A };
        static readonly uint[] StorageCodes = { 0x24, 0x7A, 0x7B, 0xEF, 0xF4, 0x154 };
        static readonly uint[] HardwareCodes = { 0x7F, 0x101, 0x124, 0x1C8, 0x20001 };

        /// <summary>The usual suspect for a stop code, which decides the steps a blue screen gets. Unknown codes count as a driver problem.</summary>
        public static CrashCause Cause(uint code)
        {
            foreach (uint c in new[] { code, code & 0x0FFFFFFF })
            {
                if (System.Array.IndexOf(GpuCodes, c) >= 0) return CrashCause.Gpu;
                if (System.Array.IndexOf(MemoryCodes, c) >= 0) return CrashCause.Memory;
                if (System.Array.IndexOf(StorageCodes, c) >= 0) return CrashCause.Storage;
                if (System.Array.IndexOf(HardwareCodes, c) >= 0) return CrashCause.Hardware;
            }
            return CrashCause.Driver;
        }
    }

    /// <summary>What a stop code usually comes from.</summary>
    public enum CrashCause { Driver, Gpu, Memory, Storage, Hardware }
}
