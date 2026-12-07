// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace IsItCooked
{
    public class DriveRow
    {
        public string Letter, Label, FileSystem, Disk, Kind, Health, Temp, Wear, PowerOnHours, Errors, UserWrite;
        public double SizeGB, FreeGB;
        public bool WriteProblem;
    }

    public static class Drives
    {
        public static List<DriveRow> List()
        {
            var rows = new List<DriveRow>();
            var disks = new Dictionary<string, Dictionary<string, string>>();
            var letterToDisk = new Dictionary<string, string>();
            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk")))
                    foreach (ManagementObject pd in s.Get())
                    {
                        var d = new Dictionary<string, string>();
                        d["name"] = "Disk " + pd["DeviceId"] + ": " + pd["FriendlyName"] + " (fw " + pd["FirmwareVersion"] + ")";
                        d["kind"] = Map(pd["BusType"], new Dictionary<int, string> { { 11, "SATA" }, { 17, "NVMe" }, { 7, "USB" }, { 8, "RAID" } }) + " " +
                                    Map(pd["MediaType"], new Dictionary<int, string> { { 3, "HDD" }, { 4, "SSD" }, { 5, "SCM" } });
                        d["health"] = Map(pd["HealthStatus"], new Dictionary<int, string> { { 0, "Healthy" }, { 1, "WARNING" }, { 2, "UNHEALTHY" }, { 5, "Unknown" } });
                        foreach (ManagementObject rc in pd.GetRelated("MSFT_StorageReliabilityCounter"))
                        {
                            d["temp"] = rc["Temperature"] + " °C";
                            d["wear"] = rc["Wear"] == null ? "" : rc["Wear"] + " %";
                            d["poh"] = rc["PowerOnHours"] == null ? "" : string.Format("{0:N0} h", rc["PowerOnHours"]);
                            object ru = rc["ReadErrorsUncorrected"], wu = rc["WriteErrorsUncorrected"];
                            d["err"] = (ru == null && wu == null) ? "n/a" : "R:" + (ru ?? "-") + " W:" + (wu ?? "-");
                        }
                        disks[pd["DeviceId"].ToString()] = d;
                    }
                using (var s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DiskNumber, DriveLetter FROM MSFT_Partition")))
                    foreach (ManagementObject pt in s.Get())
                    {
                        object dl = pt["DriveLetter"];
                        if (dl == null) continue;
                        char c = Convert.ToChar(Convert.ToUInt16(dl));
                        if (c != '\0') letterToDisk[c + ":"] = pt["DiskNumber"].ToString();
                    }
            }
            catch { }

            foreach (var di in DriveInfo.GetDrives().Where(x => x.DriveType == DriveType.Fixed && x.IsReady))
            {
                var r = new DriveRow();
                r.Letter = di.Name.Substring(0, 2);
                r.Label = di.VolumeLabel; r.FileSystem = di.DriveFormat;
                r.SizeGB = di.TotalSize / 1073741824.0; r.FreeGB = di.AvailableFreeSpace / 1073741824.0;
                string dn; Dictionary<string, string> d;
                if (letterToDisk.TryGetValue(r.Letter, out dn) && disks.TryGetValue(dn, out d))
                {
                    r.Disk = d["name"]; r.Kind = d["kind"]; r.Health = d["health"];
                    r.Temp = Get(d, "temp"); r.Wear = Get(d, "wear"); r.PowerOnHours = Get(d, "poh"); r.Errors = Get(d, "err");
                }
                bool ok; r.UserWrite = UserWriteCheck(di.RootDirectory.FullName, out ok);
                r.WriteProblem = !ok;
                rows.Add(r);
            }
            return rows;
        }

        static string Get(Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : ""; }

        static string Map(object v, Dictionary<int, string> m)
        {
            if (v == null) return "?";
            string s; return m.TryGetValue(Convert.ToInt32(v), out s) ? s : "type " + v;
        }

        /// <summary>Can a normal (non-elevated) app create files at this drive's root? Reads the ACL instead of trying,
        /// because an elevated process would always succeed.</summary>
        public static string UserWriteCheck(string root, out bool ok)
        {
            ok = true;
            try
            {
                var sec = Directory.GetAccessControl(root);
                var me = WindowsIdentity.GetCurrent().User.Value;
                var sids = new HashSet<string> { "S-1-1-0", "S-1-5-11", "S-1-5-32-545", "S-1-5-4", me };
                bool files = false, folders = false, inheritWrite = false, deny = false;
                foreach (FileSystemAccessRule r in sec.GetAccessRules(true, true, typeof(SecurityIdentifier)))
                {
                    if (!sids.Contains(r.IdentityReference.Value)) continue;
                    int raw = (int)r.FileSystemRights;
                    bool generic = (raw & 0x40000000) != 0 || (raw & 0x10000000) != 0; // GENERIC_WRITE / GENERIC_ALL
                    bool w = generic || (r.FileSystemRights & FileSystemRights.WriteData) != 0;
                    bool a = generic || (r.FileSystemRights & FileSystemRights.AppendData) != 0;
                    bool inheritOnly = (r.PropagationFlags & PropagationFlags.InheritOnly) != 0;
                    if (r.AccessControlType == AccessControlType.Deny) { if (w) deny = true; continue; }
                    if (!inheritOnly) { files |= w; folders |= a; }
                    if ((r.InheritanceFlags & InheritanceFlags.ContainerInherit) != 0 && w) inheritWrite = true;
                }
                if (deny) { ok = false; return "NO - a Deny rule blocks writes"; }
                if (files) return "Yes";
                bool sys = root.StartsWith(Environment.GetEnvironmentVariable("SystemDrive") ?? "C:", StringComparison.OrdinalIgnoreCase);
                if (folders && inheritWrite) return sys ? "Folders only (normal for the system drive)" : "Folders only";
                ok = false;
                return "NO - only admins can write here (normal apps get 'Access denied')";
            }
            catch (Exception ex) { return "? (" + ex.Message + ")"; }
        }
    }

    /// <summary>Sequential write/read throughput with full data verification, bypassing the Windows cache.</summary>
    public unsafe class DiskTest
    {
        public string Root = "C:\\";
        public long SizeMB = 4096;
        public Action<string> Log = delegate { };
        public volatile bool Stop, Running;
        public double Progress;
        public string Phase = "";
        public long Errors;

        const int Block = 8 << 20;
        const int Sector = 4096;

        public void Run()
        {
            Running = true; Stop = false; Errors = 0; Progress = 0;
            string dir = Root;
            string sysRoot = (Environment.GetEnvironmentVariable("SystemDrive") ?? "C:") + "\\";
            if (string.Equals(Root, sysRoot, StringComparison.OrdinalIgnoreCase)) dir = Path.GetTempPath();
            string path = Path.Combine(dir, "IsItCooked_disktest.tmp");
            IntPtr mem = IntPtr.Zero;
            try
            {
                long free = new DriveInfo(Root).AvailableFreeSpace;
                if (free < (SizeMB << 20) + (2L << 30)) { Log("Not enough free space on " + Root + " for a " + SizeMB + " MB test (need test size + 2 GB)."); return; }
                mem = Native.VirtualAlloc(IntPtr.Zero, new UIntPtr((ulong)Block * 2), Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
                byte* pattern = (byte*)mem, io = pattern + Block;
                ulong x = (ulong)DateTime.Now.Ticks | 1;
                for (int i = 0; i < Block / 8; i++) { x ^= x << 13; x ^= x >> 7; x ^= x << 17; ((ulong*)pattern)[i] = x; }
                long blocks = (SizeMB << 20) / Block;
                Log(string.Format("Disk test on {0}: writing {1:N0} MB to {2} (cache bypassed)...", Root, blocks * 8, path));

                Phase = "Writing";
                var h = Native.CreateFile(path, Native.GENERIC_READ | Native.GENERIC_WRITE, 0, IntPtr.Zero, Native.CREATE_ALWAYS, Native.FILE_FLAG_NO_BUFFERING | Native.FILE_FLAG_WRITE_THROUGH, IntPtr.Zero);
                if (h.IsInvalid) { Log("Cannot create the test file: " + new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message); return; }
                var sw = Stopwatch.StartNew(); var seg = Stopwatch.StartNew();
                double minSeg = double.MaxValue; int segBlocks = 0;
                using (h)
                {
                    for (long b = 0; b < blocks && !Stop; b++)
                    {
                        Fill(io, pattern, b);
                        uint done;
                        if (!Native.WriteFile(h, io, Block, out done, IntPtr.Zero) || done != Block) { Log("WRITE FAILED at " + (b * 8) + " MB: " + new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message); Errors++; break; }
                        Progress = (b + 1) / (double)blocks / 2; segBlocks++;
                        if (segBlocks == 128 || b == blocks - 1)
                        {
                            double mbps = segBlocks * 8 / seg.Elapsed.TotalSeconds;
                            minSeg = Math.Min(minSeg, mbps);
                            Log(string.Format("  write {0,6:N0} MB: {1,7:N0} MB/s", (b + 1) * 8, mbps));
                            segBlocks = 0; seg.Restart();
                        }
                    }
                    Native.FlushFileBuffers(h);
                }
                double writeMBps = blocks * 8 / sw.Elapsed.TotalSeconds;
                if (Stop) return;

                Phase = "Verifying";
                h = Native.CreateFile(path, Native.GENERIC_READ, 1, IntPtr.Zero, Native.OPEN_EXISTING, Native.FILE_FLAG_NO_BUFFERING | Native.FILE_FLAG_SEQUENTIAL_SCAN, IntPtr.Zero);
                if (h.IsInvalid) { Log("Cannot reopen the test file."); return; }
                sw.Restart();
                using (h)
                {
                    for (long b = 0; b < blocks && !Stop; b++)
                    {
                        uint done;
                        if (!Native.ReadFile(h, io, Block, out done, IntPtr.Zero) || done != Block) { Log("READ FAILED at " + (b * 8) + " MB"); Errors++; break; }
                        int bad = Verify(io, pattern, b);
                        if (bad > 0) { Errors += bad; if (Errors <= 20) Log(string.Format("DATA MISMATCH in block at {0} MB: {1}", b * 8, Dates.Count(bad, "corrupted sector"))); }
                        Progress = 0.5 + (b + 1) / (double)blocks / 2;
                    }
                }
                double readMBps = blocks * 8 / sw.Elapsed.TotalSeconds;
                Log(string.Format("RESULT {0}: write avg {1:N0} MB/s (slowest 1 GB stretch {2:N0} MB/s), read avg {3:N0} MB/s, {4}",
                    Root, writeMBps, minSeg, readMBps, Errors == 0 ? "all data verified OK" : Errors + " ERROR(S) - data did not read back correctly"));
                if (minSeg < writeMBps * 0.4) Log("  Note: write speed dropped sharply partway through - the drive's fast (SLC) cache filled up. A fuller drive has a smaller cache.");
            }
            catch (Exception ex) { Log("Disk test error: " + ex.Message); Errors++; }
            finally
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                if (mem != IntPtr.Zero) Native.VirtualFree(mem, UIntPtr.Zero, Native.MEM_RELEASE);
                Running = false; Phase = "Done"; Progress = 1;
            }
        }

        static void Fill(byte* io, byte* pattern, long block)
        {
            Buffer.MemoryCopy(pattern, io, Block, Block);
            for (int s = 0; s < Block / Sector; s++) *(ulong*)(io + (long)s * Sector) = ((ulong)block << 20 | (uint)s) ^ 0x5A17C0DE00000000UL;
        }

        static int Verify(byte* io, byte* pattern, long block)
        {
            int bad = 0;
            for (int s = 0; s < Block / Sector; s++)
            {
                ulong* a = (ulong*)(io + (long)s * Sector), e = (ulong*)(pattern + (long)s * Sector);
                bool ok = a[0] == (((ulong)block << 20 | (uint)s) ^ 0x5A17C0DE00000000UL);
                for (int i = 1; ok && i < Sector / 8; i++) if (a[i] != e[i]) ok = false;
                if (!ok) bad++;
            }
            return bad;
        }
    }
}
