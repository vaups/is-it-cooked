// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class ChangeInsightTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);
        static readonly DateTime Installed = new DateTime(2026, 11, 20, 18, 0, 0);   // 15.75 days ago: compared with the 16 days before
        static readonly DateTime LongAgo = new DateTime(2026, 1, 1);

        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        static SystemChange Driver(DateTime time, bool approximate = false)
        {
            return new SystemChange { Time = time, Kind = ChangeKind.GpuDriver, Key = "gpu-10de-2702", Name = "NVIDIA driver 581.80", Current = true, Approximate = approximate };
        }

        static CrashEvent Gpu(DateTime t) { return new CrashEvent { Time = t, Category = "GPU", Source = "nvlddmkm", Id = 13, Severity = 2, Summary = "GPU error" }; }
        static CrashEvent Bsod(DateTime t) { return new CrashEvent { Time = t, Category = "BSOD", Source = "WER", Id = 1001, Severity = 2, Summary = "0x116" }; }

        [TestMethod]
        public void GpuCrashesThatStoppedAfterADriverInstall()
        {
            var events = new List<CrashEvent>
            {
                Gpu(new DateTime(2026, 11, 10, 10, 0, 0)), Gpu(new DateTime(2026, 11, 10, 10, 3, 0)),   // one crash, two log entries
                Gpu(new DateTime(2026, 11, 15, 22, 0, 0)), Gpu(new DateTime(2026, 11, 18, 1, 0, 0)),
                Gpu(new DateTime(2026, 10, 1)),                                                            // before the 16 days
                Bsod(new DateTime(2026, 12, 1)),                                                           // not a GPU crash
            };
            var dumps = new List<DumpInfo> { new DumpInfo { FileTime = new DateTime(2026, 12, 2), FaultModule = "ntoskrnl.exe" } };
            var driver = Driver(Installed);
            var insight = ChangeInsight.Find(events, dumps, new[] { driver }, LongAgo, Now);
            Assert.IsNotNull(insight);
            Assert.AreSame(driver, insight.Change);
            Assert.IsTrue(insight.Better);
            Assert.AreEqual(Tone.Good, insight.Tone);
            Assert.AreEqual("No GPU crashes since NVIDIA driver 581.80 (Nov 20)", insight.Text);
            Assert.AreEqual("3 in the 16 days before.", insight.Detail);

            // A GPU driver crash dump after the install means it didn't stop.
            dumps.Add(new DumpInfo { FileTime = new DateTime(2026, 12, 3), FaultModule = "nvlddmkm.sys" });
            Assert.IsNull(ChangeInsight.Find(events, dumps, new[] { driver }, LongAgo, Now));
        }

        [TestMethod]
        public void GpuCrashesThatStartedAfterADriverInstall()
        {
            var events = new List<CrashEvent> { Gpu(new DateTime(2026, 11, 25)), Gpu(new DateTime(2026, 12, 2)) };
            var insight = ChangeInsight.Find(events, null, new[] { Driver(Installed) }, LongAgo, Now);
            Assert.IsNotNull(insight);
            Assert.IsFalse(insight.Better);
            Assert.AreEqual(Tone.Warn, insight.Tone);
            Assert.AreEqual("2 GPU crashes since NVIDIA driver 581.80 (Nov 20), none before", insight.Text);
            Assert.AreEqual("None in the 16 days before. The new driver may be the cause.", insight.Detail);

            Assert.IsNull(ChangeInsight.Find(events, null, new[] { Driver(Installed) }, new DateTime(2026, 11, 15), Now),
                          "the logs don't reach back far enough to say there were none before");
            Assert.IsNull(ChangeInsight.Find(events.GetRange(0, 1), null, new[] { Driver(Installed) }, LongAgo, Now), "one crash is not a pattern");
        }

        [TestMethod]
        public void TooSoonToTell()
        {
            var events = new List<CrashEvent> { Gpu(Now.AddDays(-3)), Gpu(Now.AddDays(-5)) };
            Assert.IsNull(ChangeInsight.Find(events, null, new[] { Driver(Now.AddDays(-1)) }, LongAgo, Now));
            Assert.IsNull(ChangeInsight.Find(events, null, new SystemChange[0], LongAgo, Now));
            Assert.IsNull(ChangeInsight.Find(null, null, null, LongAgo, Now));
        }

        [TestMethod]
        public void AFirstSeenDriverSaysSo()
        {
            var events = new List<CrashEvent> { Gpu(new DateTime(2026, 11, 10)) };
            var insight = ChangeInsight.Find(events, null, new[] { Driver(Installed, approximate: true) }, LongAgo, Now);
            Assert.AreEqual("No GPU crashes since NVIDIA driver 581.80 (Nov 20)", insight.Text);
            Assert.AreEqual("1 in the 16 days before. Date: when the app first saw it.", insight.Detail);
        }

        [TestMethod]
        public void AWindowsUpgradeCountsEveryKindOfCrash()
        {
            var upgrade = new SystemChange { Time = new DateTime(2026, 11, 1), Kind = ChangeKind.WindowsUpgrade, Key = "windows", Name = "Windows upgrade", Current = true };
            var changes = new List<SystemChange>
            {
                upgrade,
                Driver(Installed),   // newer, but there are no GPU crashes either side of it
                new SystemChange { Time = new DateTime(2026, 11, 25), Kind = ChangeKind.WindowsUpdate, Key = "windows-update", Name = "Windows update", Current = true },
                new SystemChange { Time = new DateTime(2026, 11, 28), Kind = ChangeKind.Bios, Key = "bios", Name = "BIOS F12", Current = false },
            };
            var events = new List<CrashEvent> { Bsod(new DateTime(2026, 10, 10)), Bsod(new DateTime(2026, 10, 20)) };
            var insight = ChangeInsight.Find(events, null, changes, LongAgo, Now);
            Assert.AreSame(upgrade, insight.Change, "monthly updates and BIOS versions no longer in use are not compared");
            Assert.AreEqual("No crashes since the Windows upgrade (Nov 1)", insight.Text);
            Assert.AreEqual("2 in the 36 days before.", insight.Detail);
        }
    }
}
