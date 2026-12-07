// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace IsItCooked
{
    public class DumpDriver
    {
        public string Name;
        public ulong Base;
        public uint Size;
        public uint TimeStamp;
    }

    public class DumpInfo
    {
        public string Path;
        public DateTime FileTime;
        public long FileSize;
        public uint BugCheck;
        public ulong P1, P2, P3, P4;
        public uint DumpType;
        public uint Build;
        public uint Processors;
        public DateTime? CrashTime;
        public List<DumpDriver> Drivers = new List<DumpDriver>();
        public string FaultModule;
        public string FaultLabel;
        public string AccessInfo;
        public List<string> StackFrames = new List<string>();
        public List<string> StackModules = new List<string>();
        public List<string> Notes = new List<string>();
        public string Error;
        public uint Code { get { return BugCheck & 0x0FFFFFFF; } }
        public string BugCheckName { get { return BugChecks.Name(BugCheck); } }
    }

    /// <summary>
    /// Minimal parser for Windows 64-bit kernel minidumps (PAGEDU64 + TRIAGE_DUMP).
    /// No symbols: maps addresses to loaded drivers and scans the faulting thread's raw stack.
    /// </summary>
    public static class DumpAnalyzer
    {
        const uint SIG_PAGE = 0x45474150; // "PAGE"
        const uint SIG_DU64 = 0x34365544; // "DU64"
        const int TRIAGE = 0x2000;

        static uint U32(byte[] d, long o) { return BitConverter.ToUInt32(d, (int)o); }
        static ulong U64(byte[] d, long o) { return BitConverter.ToUInt64(d, (int)o); }

        public static DumpInfo Analyze(string path)
        {
            var info = new DumpInfo();
            info.Path = path;
            try
            {
                var fi = new FileInfo(path);
                info.FileTime = fi.LastWriteTime;
                info.FileSize = fi.Length;
                byte[] d;
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    int toRead = (int)Math.Min(fs.Length, 64L * 1024 * 1024);
                    d = new byte[toRead];
                    int off = 0;
                    while (off < toRead) { int n = fs.Read(d, off, toRead - off); if (n <= 0) break; off += n; }
                }
                if (d.Length < 0x2100 || U32(d, 0) != SIG_PAGE || U32(d, 4) != SIG_DU64)
                {
                    info.Error = "Not a 64-bit Windows kernel dump (unexpected signature).";
                    return info;
                }
                info.Build = U32(d, 0x0C);
                info.Processors = U32(d, 0x34);
                info.BugCheck = U32(d, 0x38);
                info.P1 = U64(d, 0x40); info.P2 = U64(d, 0x48); info.P3 = U64(d, 0x50); info.P4 = U64(d, 0x58);
                info.DumpType = U32(d, 0xF98);
                long st = (long)U64(d, 0xFA8);
                if (st > 0) { try { info.CrashTime = DateTime.FromFileTimeUtc(st).ToLocalTime(); } catch { } }
                ParseTriage(d, info);
                Interpret(d, info);
            }
            catch (Exception ex) { info.Error = ex.GetType().Name + ": " + ex.Message; }
            return info;
        }

        // Triage section state (file offsets)
        class Triage { public uint StackOff, StackSize; public ulong TopOfStack; public bool Ok; }

        [ThreadStatic] static Triage lastTriage;   // per thread, so two dumps can be read at once

        static void ParseTriage(byte[] d, DumpInfo info)
        {
            var t = new Triage();
            lastTriage = t;
            uint sizeOfDump = U32(d, TRIAGE + 0x04);
            uint driverListOff = U32(d, TRIAGE + 0x30);
            uint driverCount = U32(d, TRIAGE + 0x34);
            uint stringPoolOff = U32(d, TRIAGE + 0x38);
            uint stringPoolSize = U32(d, TRIAGE + 0x3C);
            t.StackOff = U32(d, TRIAGE + 0x28);
            t.StackSize = U32(d, TRIAGE + 0x2C);
            t.TopOfStack = U64(d, TRIAGE + 0x48);
            bool plausible = sizeOfDump > 0 && sizeOfDump <= d.Length + 4096 && driverListOff < d.Length && driverCount > 0 && driverCount < 4000;
            if (!plausible)
            {
                info.Notes.Add("No triage section (dump type " + info.DumpType + "); only the header was analyzed.");
                return;
            }
            t.Ok = t.StackOff > 0 && t.StackSize > 0 && t.StackOff + (long)t.StackSize <= d.Length;
            int[] sizes = { 0x90, 0xA8, 0x98, 0xA0, 0xB0, 0xB8, 0xC0, 0x88 };
            foreach (int es in sizes)
            {
                var list = TryDrivers(d, driverListOff, driverCount, es, stringPoolOff, stringPoolSize);
                if (list != null) { info.Drivers = list; break; }
            }
            if (info.Drivers.Count == 0) info.Notes.Add("Driver list layout not recognized.");
        }

        static List<DumpDriver> TryDrivers(byte[] d, uint off, uint count, int es, uint spOff, uint spSize)
        {
            var list = new List<DumpDriver>();
            for (long i = 0; i < count; i++)
            {
                long e = off + i * es;
                if (e + es > d.Length) return null;
                uint nameOff = U32(d, e);
                ulong dllBase = U64(d, e + 0x38);
                uint size = U32(d, e + 0x48);
                if (dllBase < 0xFFFF800000000000UL || size == 0 || size > 0x40000000) return null;
                if (nameOff < 8 || nameOff + 8 >= d.Length) return null;
                if (spSize > 0 && (nameOff < spOff || nameOff >= (long)spOff + spSize)) return null;
                uint len = U32(d, nameOff);
                if (len == 0 || len > 300 || nameOff + 4 + (long)len * 2 > d.Length) return null;
                var drv = new DumpDriver();
                drv.Name = Encoding.Unicode.GetString(d, (int)nameOff + 4, (int)len * 2).TrimEnd('\0');
                drv.Name = drv.Name.Substring(drv.Name.LastIndexOf('\\') + 1);
                drv.Base = dllBase;
                drv.Size = size;
                if (es == 0x90) drv.TimeStamp = U32(d, e + 0x88);
                else if (es == 0xA8) drv.TimeStamp = U32(d, e + 0xA4);
                list.Add(drv);
            }
            return list;
        }

        public static DumpDriver FindDriver(List<DumpDriver> drivers, ulong addr)
        {
            foreach (var dr in drivers)
                if (addr >= dr.Base && addr < dr.Base + dr.Size) return dr;
            return null;
        }

        static string Label(List<DumpDriver> drivers, ulong addr)
        {
            var dr = FindDriver(drivers, addr);
            return dr == null ? null : dr.Name + "+0x" + (addr - dr.Base).ToString("x");
        }

        static long StackFileOffset(ulong addr, int bytes)
        {
            var t = lastTriage;
            if (t == null || !t.Ok) return -1;
            if (addr >= t.TopOfStack && addr + (ulong)bytes <= t.TopOfStack + t.StackSize)
                return t.StackOff + (long)(addr - t.TopOfStack);
            return -1;
        }

        static void Interpret(byte[] d, DumpInfo info)
        {
            uint c = info.Code;
            ulong addr = 0;
            if (c == 0x7E || c == 0x8E || c == 0x1E || c == 0x3B || c == 0x116 || c == 0x117) addr = info.P2;
            else if (c == 0xD1 || c == 0x0A) addr = info.P4;
            else if (c == 0x50) addr = info.P3;
            else if (c == 0xBE || c == 0xFC) addr = info.P1;   // the read-only or no-execute address it tried to write to or run
            if (addr != 0 && info.Drivers.Count > 0)
            {
                var dr = FindDriver(info.Drivers, addr);
                if (dr != null) { info.FaultModule = dr.Name; info.FaultLabel = dr.Name + "+0x" + (addr - dr.Base).ToString("x"); }
                else info.FaultLabel = "0x" + addr.ToString("x") + " (not inside any loaded driver)";
            }

            ulong scanFrom = 0;
            // 0x7E / 0x8E: P3 = exception record, P4 = context record (both normally on the faulting stack)
            if (c == 0x7E || c == 0x8E)
            {
                long er = StackFileOffset(info.P3, 0x30);
                if (er >= 0)
                {
                    uint exCode = U32(d, er);
                    uint nParams = U32(d, er + 0x18);
                    if (exCode == 0xC0000005 && nParams >= 2)
                    {
                        ulong kind = U64(d, er + 0x20), target = U64(d, er + 0x28);
                        string verb = kind == 0 ? "read from" : kind == 1 ? "write to" : kind == 8 ? "execute at" : "access";
                        info.AccessInfo = "Access violation: tried to " + verb + " address 0x" + target.ToString("x") +
                            (target < 0x10000 ? " (near-NULL pointer)" : target >= 0xFFFF800000000000UL ? " (kernel address)" : "");
                    }
                    else info.AccessInfo = "Exception code 0x" + exCode.ToString("X8");
                }
                long cr = StackFileOffset(info.P4, 0x100);
                if (cr >= 0) scanFrom = U64(d, cr + 0x98); // CONTEXT.Rsp
            }

            var t = lastTriage;
            if (t != null && t.Ok && info.Drivers.Count > 0)
            {
                long start = t.StackOff;
                long fromOff = scanFrom != 0 ? StackFileOffset(scanFrom, 8) : -1;
                if (fromOff >= 0) start = fromOff;
                else info.Notes.Add("Stack scan starts at the bugcheck frame (exception context not found in stack data).");
                long end = t.StackOff + (long)t.StackSize;
                for (long p = start; p + 8 <= end && info.StackFrames.Count < 48; p += 8)
                {
                    string l = Label(info.Drivers, U64(d, p));
                    if (l != null) info.StackFrames.Add(l);
                }
                string prev = null; int run = 0;
                foreach (var f in info.StackFrames)
                {
                    string m = f.Substring(0, f.IndexOf('+'));
                    if (m == prev) { run++; continue; }
                    if (prev != null) info.StackModules.Add(prev + (run > 1 ? " x" + run : ""));
                    prev = m; run = 1;
                }
                if (prev != null) info.StackModules.Add(prev + (run > 1 ? " x" + run : ""));
            }
        }

        public static string Format(DumpInfo i)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Dump file : " + i.Path + "  (" + (i.FileSize / 1024) + " KB, written " + i.FileTime + ")");
            if (i.Error != null) { sb.AppendLine("ERROR     : " + i.Error); return sb.ToString(); }
            sb.AppendLine("Crash time: " + (i.CrashTime.HasValue ? i.CrashTime.Value.ToString() : "?") + "   Windows build " + i.Build + ", " + i.Processors + " logical CPUs, dump type " + i.DumpType);
            sb.AppendLine(string.Format("Bugcheck  : 0x{0:X8} {1}", i.BugCheck, i.BugCheckName));
            sb.AppendLine(string.Format("Params    : 0x{0:x}, 0x{1:x}, 0x{2:x}, 0x{3:x}", i.P1, i.P2, i.P3, i.P4));
            string hint = BugChecks.Hint(i.BugCheck);
            if (hint != null) sb.AppendLine("Meaning   : " + hint);
            if (i.FaultLabel != null) sb.AppendLine("Fault at  : " + i.FaultLabel);
            if (i.AccessInfo != null) sb.AppendLine("Detail    : " + i.AccessInfo);
            if (i.StackModules.Count > 0) sb.AppendLine("Stack     : " + string.Join("  ->  ", i.StackModules.ToArray()) + "   (newest first, raw scan)");
            if (i.StackFrames.Count > 0) sb.AppendLine("Frames    : " + string.Join(", ", i.StackFrames.Take(16).ToArray()));
            if (i.FaultModule != null)
            {
                var dr = i.Drivers.FirstOrDefault(x => x.Name == i.FaultModule);
                if (dr != null && dr.TimeStamp > 946684800 && dr.TimeStamp < 2000000000)
                    sb.AppendLine("Module    : " + dr.Name + " built " + new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(dr.TimeStamp).ToString("yyyy-MM-dd"));
            }
            sb.AppendLine("Drivers   : " + i.Drivers.Count + " loaded at crash time");
            foreach (var n in i.Notes) sb.AppendLine("Note      : " + n);
            return sb.ToString();
        }
    }
}
