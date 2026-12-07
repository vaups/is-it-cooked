// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>
    /// Builds small fake kernel minidumps with the layout DumpAnalyzer reads (PAGEDU64 header + triage section),
    /// so the parser can be tested without shipping real crash dumps (which hold private data).
    /// </summary>
    sealed class FakeDump
    {
        public const ulong Stack = 0xFFFFF00012340000;          // virtual address of the saved stack
        public const ulong Nt = 0xFFFFF80000000000, Dxg = 0xFFFFF80010000000, Nv = 0xFFFFF80020000000;
        const int TriageAt = 0x2000, DriversAt = 0x2100, NamesAt = 0x2400, StackAt = 0x3000, StackSize = 0x1000;

        public readonly byte[] Bytes = new byte[0x6000];
        int nextName = NamesAt;

        public FakeDump(uint bugCheck, ulong p1 = 0, ulong p2 = 0, ulong p3 = 0, ulong p4 = 0, bool triage = true)
        {
            U32(0, 0x45474150); U32(4, 0x34365544);              // "PAGE" "DU64"
            U32(0x0C, 26100);                                    // Windows build
            U32(0x34, 16);                                       // logical CPUs
            U32(0x38, bugCheck);
            U64(0x40, p1); U64(0x48, p2); U64(0x50, p3); U64(0x58, p4);
            U32(0xF98, 4);                                       // dump type
            U64(0xFA8, (ulong)CrashTimeUtc.ToFileTimeUtc());
            if (!triage) return;
            U32(TriageAt + 0x04, (uint)Bytes.Length);
            U32(TriageAt + 0x28, StackAt); U32(TriageAt + 0x2C, StackSize);
            U32(TriageAt + 0x30, DriversAt); U32(TriageAt + 0x34, 3);
            U32(TriageAt + 0x38, NamesAt); U32(TriageAt + 0x3C, 0x200);
            U64(TriageAt + 0x48, Stack);
            Driver(0, @"\SystemRoot\system32\ntoskrnl.exe", Nt, 0x1000000, 0);
            Driver(1, @"\SystemRoot\System32\drivers\dxgkrnl.sys", Dxg, 0x500000, 0);
            Driver(2, @"\SystemRoot\System32\DriverStore\FileRepository\nv_dispi.inf_amd64\nvlddmkm.sys", Nv, 0x6000000, 1730000000);
        }

        public static readonly DateTime CrashTimeUtc = new DateTime(2026, 11, 20, 21, 14, 5, DateTimeKind.Utc);

        void Driver(int i, string path, ulong dllBase, uint size, uint timeStamp)
        {
            int e = DriversAt + i * 0x90;
            U32(e, (uint)nextName);
            U64(e + 0x38, dllBase);
            U32(e + 0x48, size);
            U32(e + 0x88, timeStamp);
            U32(nextName, (uint)path.Length);
            Encoding.Unicode.GetBytes(path).CopyTo(Bytes, nextName + 4);
            nextName += 4 + path.Length * 2 + 8;
        }

        /// <summary>Writes an 8-byte value into the saved stack, at this many bytes above its top.</summary>
        public void StackValue(int offset, ulong value) { U64(StackAt + offset, value); }

        public void U32(int o, uint v) { BitConverter.GetBytes(v).CopyTo(Bytes, o); }
        public void U64(int o, ulong v) { BitConverter.GetBytes(v).CopyTo(Bytes, o); }

        public string Save(string folder)
        {
            string path = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".dmp");
            File.WriteAllBytes(path, Bytes);
            return path;
        }
    }

    [TestClass]
    public class DumpAnalyzerTests
    {
        string folder;

        [TestInitialize]
        public void Init() { folder = Path.Combine(Path.GetTempPath(), "IsItCooked.Tests", Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder); }

        [TestCleanup]
        public void Cleanup() { try { Directory.Delete(folder, true); } catch { } }

        /// <summary>A 0x7E crash in the NVIDIA driver: NULL-pointer read, with the exception and context records on the stack.</summary>
        FakeDump NvidiaCrash()
        {
            var d = new FakeDump(0x1000007E, 0xFFFFFFFFC0000005, FakeDump.Nv + 0x26c151, FakeDump.Stack + 0x100, FakeDump.Stack + 0x200);
            d.StackValue(0x100, 0xC0000005);              // EXCEPTION_RECORD.ExceptionCode: access violation
            d.StackValue(0x118, 2);                       // NumberParameters
            d.StackValue(0x120, 0);                       // 0 = read
            d.StackValue(0x128, 0x8);                     // address it tried to read
            d.StackValue(0x200 + 0x98, FakeDump.Stack + 0x400);   // CONTEXT.Rsp: the stack scan starts here
            d.StackValue(0x400, FakeDump.Nv + 0x1000);
            d.StackValue(0x408, FakeDump.Nv + 0x2000);
            d.StackValue(0x410, 0x1234);                  // not a code address: skipped
            d.StackValue(0x418, FakeDump.Dxg + 0x500);
            d.StackValue(0x420, FakeDump.Nt + 0x10);
            return d;
        }

        [TestMethod]
        public void ReadsTheHeader()
        {
            var i = DumpAnalyzer.Analyze(NvidiaCrash().Save(folder));
            Assert.IsNull(i.Error);
            Assert.AreEqual(0x1000007Eu, i.BugCheck);
            Assert.AreEqual(0x7Eu, i.Code);
            Assert.AreEqual("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", i.BugCheckName);
            Assert.AreEqual(26100u, i.Build);
            Assert.AreEqual(16u, i.Processors);
            Assert.AreEqual(4u, i.DumpType);
            Assert.AreEqual(FakeDump.Nv + 0x26c151, i.P2);
            Assert.AreEqual(FakeDump.CrashTimeUtc.ToLocalTime(), i.CrashTime);
        }

        [TestMethod]
        public void ReadsTheDriverListAndStripsFolders()
        {
            var i = DumpAnalyzer.Analyze(NvidiaCrash().Save(folder));
            Assert.AreEqual(3, i.Drivers.Count);
            CollectionAssert.AreEqual(new[] { "ntoskrnl.exe", "dxgkrnl.sys", "nvlddmkm.sys" }, i.Drivers.ConvertAll(x => x.Name));
            Assert.AreEqual(FakeDump.Nv, i.Drivers[2].Base);
            Assert.AreEqual(1730000000u, i.Drivers[2].TimeStamp);
        }

        [TestMethod]
        public void BlamesTheDriverThatCrashed()
        {
            var i = DumpAnalyzer.Analyze(NvidiaCrash().Save(folder));
            Assert.AreEqual("nvlddmkm.sys", i.FaultModule);
            Assert.AreEqual("nvlddmkm.sys+0x26c151", i.FaultLabel);
            Assert.AreEqual("Access violation: tried to read from address 0x8 (near-NULL pointer)", i.AccessInfo);
        }

        [TestMethod]
        public void ScansTheStackFromTheExceptionContext()
        {
            var i = DumpAnalyzer.Analyze(NvidiaCrash().Save(folder));
            CollectionAssert.AreEqual(new[] { "nvlddmkm.sys+0x1000", "nvlddmkm.sys+0x2000", "dxgkrnl.sys+0x500", "ntoskrnl.exe+0x10" }, i.StackFrames);
            CollectionAssert.AreEqual(new[] { "nvlddmkm.sys x2", "dxgkrnl.sys", "ntoskrnl.exe" }, i.StackModules);
            Assert.AreEqual(0, i.Notes.Count, string.Join(" | ", i.Notes));
        }

        [TestMethod]
        public void FormatsAReadableSummary()
        {
            string text = DumpAnalyzer.Format(DumpAnalyzer.Analyze(NvidiaCrash().Save(folder)));
            StringAssert.Contains(text, "Bugcheck  : 0x1000007E SYSTEM_THREAD_EXCEPTION_NOT_HANDLED");
            StringAssert.Contains(text, "Meaning   : A system thread raised an exception");
            StringAssert.Contains(text, "Fault at  : nvlddmkm.sys+0x26c151");
            StringAssert.Contains(text, "Detail    : Access violation: tried to read from address 0x8 (near-NULL pointer)");
            StringAssert.Contains(text, "Stack     : nvlddmkm.sys x2  ->  dxgkrnl.sys  ->  ntoskrnl.exe");
            StringAssert.Contains(text, "Module    : nvlddmkm.sys built 2024-10-27");
            StringAssert.Contains(text, "Drivers   : 3 loaded at crash time");
        }

        [TestMethod]
        public void UsesTheRightParameterForEachStopCode()
        {
            var d1 = DumpAnalyzer.Analyze(new FakeDump(0xD1, p4: FakeDump.Dxg + 0x1234).Save(folder));
            Assert.AreEqual("dxgkrnl.sys+0x1234", d1.FaultLabel);
            Assert.IsNull(d1.AccessInfo);

            var d116 = DumpAnalyzer.Analyze(new FakeDump(0x116, p2: FakeDump.Nv + 0x10).Save(folder));
            Assert.AreEqual("nvlddmkm.sys", d116.FaultModule);

            var dbe = DumpAnalyzer.Analyze(new FakeDump(0xBE, p1: FakeDump.Dxg + 0x1736).Save(folder));
            Assert.AreEqual("dxgkrnl.sys+0x1736", dbe.FaultLabel, "0xBE: the read-only address it tried to write to");

            var d50 = DumpAnalyzer.Analyze(new FakeDump(0x50, p3: 0xFFFFF900DEADBEEF).Save(folder));
            Assert.IsNull(d50.FaultModule);
            Assert.AreEqual("0xfffff900deadbeef (not inside any loaded driver)", d50.FaultLabel);
        }

        [TestMethod]
        public void SaysWhenTheStackScanHasNoContext()
        {
            var d = new FakeDump(0xD1, p4: FakeDump.Dxg + 0x1234);
            d.StackValue(0x0, FakeDump.Nt + 0x20);
            var i = DumpAnalyzer.Analyze(d.Save(folder));
            CollectionAssert.AreEqual(new[] { "ntoskrnl.exe+0x20" }, i.StackFrames);
            StringAssert.Contains(string.Join(" | ", i.Notes), "Stack scan starts at the bugcheck frame");
        }

        [TestMethod]
        public void HeaderOnlyDumpsStillGiveTheStopCode()
        {
            var i = DumpAnalyzer.Analyze(new FakeDump(0x124, triage: false).Save(folder));
            Assert.IsNull(i.Error);
            Assert.AreEqual("WHEA_UNCORRECTABLE_ERROR", i.BugCheckName);
            Assert.AreEqual(0, i.Drivers.Count);
            Assert.IsNull(i.FaultLabel);
            StringAssert.Contains(string.Join(" | ", i.Notes), "No triage section");
        }

        [TestMethod]
        public void RejectsFilesThatAreNotKernelDumps()
        {
            string notDump = Path.Combine(folder, "notes.dmp");
            File.WriteAllText(notDump, new string('x', 0x3000));
            StringAssert.Contains(DumpAnalyzer.Analyze(notDump).Error, "Not a 64-bit Windows kernel dump");

            var cut = new byte[0x1000];
            Array.Copy(NvidiaCrash().Bytes, cut, cut.Length);
            string truncated = Path.Combine(folder, "cut.dmp");
            File.WriteAllBytes(truncated, cut);
            StringAssert.Contains(DumpAnalyzer.Analyze(truncated).Error, "Not a 64-bit Windows kernel dump");
        }

        [TestMethod]
        public void MissingFilesGiveAnErrorInsteadOfThrowing()
        {
            var i = DumpAnalyzer.Analyze(Path.Combine(folder, "gone.dmp"));
            StringAssert.Contains(i.Error, "FileNotFoundException");
            StringAssert.Contains(DumpAnalyzer.Format(i), "ERROR     :");
        }
    }
}
