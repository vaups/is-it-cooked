// SPDX-License-Identifier: GPL-3.0-or-later
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class BugCheckTests
    {
        [TestMethod]
        public void KnownCodesHaveTheirWindowsNames()
        {
            Assert.AreEqual("SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", BugChecks.Name(0x7E));
            Assert.AreEqual("WHEA_UNCORRECTABLE_ERROR", BugChecks.Name(0x124));
            Assert.AreEqual("VIDEO_TDR_FAILURE", BugChecks.Name(0x116));
            Assert.AreEqual("DPC_WATCHDOG_VIOLATION", BugChecks.Name(0x133));
            Assert.AreEqual("STATUS_SYSTEM_PROCESS_TERMINATED", BugChecks.Name(0xC000021A));
            Assert.AreEqual("ATTEMPTED_WRITE_TO_READONLY_MEMORY", BugChecks.Name(0xBE));
            Assert.AreEqual(CrashCause.Driver, BugChecks.Cause(0xBE));
        }

        [TestMethod]
        public void FlagBitsAreIgnored()
        {
            // Windows sets 0x10000000 on many stop codes ("0x1000007E"); it is the same crash.
            Assert.AreEqual(BugChecks.Name(0x7E), BugChecks.Name(0x1000007E));
            Assert.AreEqual(BugChecks.Hint(0x7E), BugChecks.Hint(0x1000007E));
        }

        [TestMethod]
        public void UnknownCodesSaySo()
        {
            Assert.AreEqual("(unknown code)", BugChecks.Name(0x12345));
            Assert.IsNull(BugChecks.Hint(0x12345));
            Assert.IsNull(BugChecks.Hint(0x1C8), "a code can have a name without a hint");
        }

        [TestMethod]
        public void EveryHintBelongsToANamedCode()
        {
            var named = BugChecks.NamedCodes.ToList();
            foreach (uint code in BugChecks.HintedCodes)
                CollectionAssert.Contains(named, code, string.Format("0x{0:X} has a hint but no name", code));
        }

        [TestMethod]
        public void NamesLookLikeWindowsStopCodeNames()
        {
            foreach (uint code in BugChecks.NamedCodes)
                Assert.IsTrue(Regex.IsMatch(BugChecks.Name(code), "^[A-Z0-9_]+$"), string.Format("0x{0:X}: {1}", code, BugChecks.Name(code)));
        }

        [TestMethod]
        public void HintsAreFullSentences()
        {
            foreach (uint code in BugChecks.HintedCodes)
            {
                string h = BugChecks.Hint(code);
                Assert.IsFalse(string.IsNullOrWhiteSpace(h), string.Format("0x{0:X}", code));
                Assert.IsTrue(h.EndsWith("."), string.Format("0x{0:X}: {1}", code, h));
                Assert.IsTrue(char.IsUpper(h[0]), string.Format("0x{0:X}: {1}", code, h));
            }
        }

        [TestMethod]
        public void LiveDumpsAreNotCalledCrashes()
        {
            // Live dumps are snapshots Windows takes while it keeps running; telling people they "crashed" would scare them for nothing.
            foreach (uint code in new uint[] { 0x141, 0x193, 0x1A8, 0x1B0, 0x1B8 })
                StringAssert.Contains(BugChecks.Hint(code), "Not a crash by itself", string.Format("0x{0:X}", code));
        }

        [TestMethod]
        public void OnlyGpuHangsCountAsGpuCrashes()
        {
            Assert.IsTrue(BugChecks.IsGpuHang(0x141));
            Assert.IsTrue(BugChecks.IsGpuHang(0x117));
            // 0x193: Windows caught a display driver fault and carried on. Fifteen of them once read as "16 GPU crashes".
            foreach (uint code in new uint[] { 0x193, 0x1A8, 0x1B0, 0x1B8, 0x15E })
                Assert.IsFalse(BugChecks.IsGpuHang(code), string.Format("0x{0:X}", code));
        }

        [TestMethod]
        public void BlackScreenCodesUsedByTheFindingsAreKnown()
        {
            Assert.AreEqual("VIDEO_MINIPORT_BLACK_SCREEN_LIVEDUMP", BugChecks.Name(0x1B8));
            Assert.AreEqual("DXGKRNL_BLACK_SCREEN_LIVEDUMP", BugChecks.Name(0x1A8));
        }
    }
}
