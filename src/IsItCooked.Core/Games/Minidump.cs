// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;

namespace IsItCooked
{
    /// <summary>What a program's crash dump says: which program, when, the error code and the module it happened in.</summary>
    public sealed class MinidumpInfo
    {
        /// <summary>When the dump was written (local time), or null when it doesn't say.</summary>
        public DateTime? Time;
        /// <summary>The program's own exe, as a file name ("cs2.exe"): the first module in the dump.</summary>
        public string MainModule;
        /// <summary>The exception code (0xC0000005 is an access violation), or 0 when the dump has no exception.</summary>
        public uint Code;
        /// <summary>The module the exception happened in, as a file name ("nvwgf2umx.dll"), or null.</summary>
        public string FaultModule;
    }

    /// <summary>
    /// Reads the few parts of a user-mode minidump (MDMP) the Games page needs: the header's time, the module list and the
    /// exception. Reads the file only (shared, so a dump being written is fine) and seeks, so big dumps cost no more.
    /// </summary>
    public static class Minidump
    {
        const uint Signature = 0x504D444D;   // "MDMP"
        const uint ModuleListStream = 4, ExceptionStream = 6;
        const int ModuleSize = 108;          // MINIDUMP_MODULE
        const int MaxModules = 4096, MaxStreams = 256;

        /// <summary>The dump's facts, or null when the file can't be read or isn't a minidump. Never throws.</summary>
        public static MinidumpInfo Read(string path)
        {
            try
            {
                using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    return Read(s);
            }
            catch { return null; }
        }

        /// <summary>The dump's facts from a seekable stream, or null when it isn't a minidump. Never throws.</summary>
        public static MinidumpInfo Read(Stream s)
        {
            try
            {
                var r = new BinaryReader(s);
                if (s.Length < 32 || r.ReadUInt32() != Signature) return null;
                r.ReadUInt32();                         // version
                uint streams = r.ReadUInt32(), dir = r.ReadUInt32();
                r.ReadUInt32();                         // checksum
                uint stamp = r.ReadUInt32();
                if (streams > MaxStreams || dir + 12L * streams > s.Length) return null;

                var info = new MinidumpInfo();
                if (stamp != 0) info.Time = DateTimeOffset.FromUnixTimeSeconds(stamp).LocalDateTime;
                long modules = -1, exception = -1;
                for (int i = 0; i < streams; i++)
                {
                    s.Position = dir + 12L * i;
                    uint type = r.ReadUInt32(); r.ReadUInt32(); uint rva = r.ReadUInt32();
                    if (type == ModuleListStream && modules < 0) modules = rva;
                    if (type == ExceptionStream && exception < 0) exception = rva;
                }

                var list = modules >= 0 ? Modules(s, r, modules) : new Module[0];
                if (list.Length > 0) info.MainModule = FileName(list[0].Name);
                if (exception >= 0 && exception + 32 <= s.Length)
                {
                    s.Position = exception + 8;         // ThreadId, alignment
                    info.Code = r.ReadUInt32();
                    r.ReadUInt32(); r.ReadUInt64();     // flags, nested record
                    ulong address = r.ReadUInt64();
                    foreach (var m in list)
                        if (address >= m.Base && address < m.Base + m.Size) { info.FaultModule = FileName(m.Name); break; }
                }
                return info;
            }
            catch { return null; }
        }

        struct Module { public ulong Base; public uint Size; public string Name; }

        static Module[] Modules(Stream s, BinaryReader r, long rva)
        {
            if (rva + 4 > s.Length) return new Module[0];
            s.Position = rva;
            uint count = r.ReadUInt32();
            if (count > MaxModules || rva + 4 + (long)count * ModuleSize > s.Length) return new Module[0];
            var list = new Module[count];
            for (int i = 0; i < count; i++)
            {
                s.Position = rva + 4 + (long)i * ModuleSize;
                list[i].Base = r.ReadUInt64();
                list[i].Size = r.ReadUInt32();
                r.ReadUInt32(); r.ReadUInt32();         // checksum, time stamp
                uint name = r.ReadUInt32();
                list[i].Name = Text(s, r, name);
            }
            return list;
        }

        /// <summary>A MINIDUMP_STRING: its length in bytes, then UTF-16 text.</summary>
        static string Text(Stream s, BinaryReader r, uint rva)
        {
            if (rva + 4L > s.Length) return null;
            s.Position = rva;
            uint bytes = r.ReadUInt32();
            if (bytes > 2048 || rva + 4L + bytes > s.Length) return null;
            return Encoding.Unicode.GetString(r.ReadBytes((int)bytes));
        }

        static string FileName(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int i = path.LastIndexOfAny(new[] { '\\', '/' });
            return i >= 0 ? path.Substring(i + 1) : path;
        }
    }
}
