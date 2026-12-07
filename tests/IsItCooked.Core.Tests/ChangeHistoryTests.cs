// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class ChangeHistoryTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);
        const string Pnp = @"PCI\VEN_10DE&DEV_2702&SUBSYS_513E1458&REV_A1\4&2A1B7C3&0&0019";
        const string Display = "{4d36e968-e325-11ce-bfc1-08002be10318}";

        [TestInitialize]
        public void Init() { Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture; }

        /// <summary>One device install as it appears in C:\Windows\INF\setupapi.dev.log.</summary>
        static IEnumerable<string> Install(string device, string start, string classGuid, string version, string status = "SUCCESS")
        {
            yield return ">>>  [Device Install (Hardware initiated) - " + device + "]";
            yield return ">>>  Section start " + start;
            yield return "     ump: Creating Install Process: DrvInst.exe";
            yield return "     dvs:                Class GUID     - " + classGuid;
            yield return "     dvs:                Driver Version - 11/11/2026," + version;
            yield return "<<<  Section end " + start;
            yield return "<<<  [Exit status: " + status + "]";
        }

        static SystemChange Driver(DateTime time, string version, bool current)
        {
            return new SystemChange { Time = time, Kind = ChangeKind.GpuDriver, Key = "gpu-10de-2702", Name = GpuDrivers.Name("NVIDIA", version), Current = current };
        }

        [TestMethod]
        public void GpuDriversGetTheNamesPeopleKnow()
        {
            Assert.AreEqual("gpu-10de-2702", GpuDrivers.Key(Pnp));
            Assert.IsNull(GpuDrivers.Key(@"ROOT\BasicDisplay\0000"));
            Assert.AreEqual("NVIDIA", GpuDrivers.Vendor(Pnp));
            Assert.AreEqual("AMD", GpuDrivers.Vendor(@"PCI\VEN_1002&DEV_744C"));
            Assert.AreEqual("Intel", GpuDrivers.Vendor(@"PCI\VEN_8086&DEV_A780"));
            Assert.AreEqual("GPU", GpuDrivers.Vendor(@"PCI\VEN_1234&DEV_1111"));
            Assert.AreEqual("621.47", GpuDrivers.FriendlyVersion("NVIDIA", "32.0.16.2147"));
            Assert.AreEqual("581.80", GpuDrivers.FriendlyVersion("NVIDIA", "32.0.15.8180"));
            Assert.AreEqual("566.03", GpuDrivers.FriendlyVersion("NVIDIA", "32.0.15.6603"));
            Assert.AreEqual("32.0.12033.1030", GpuDrivers.FriendlyVersion("AMD", "32.0.12033.1030"));
            Assert.AreEqual("NVIDIA driver 621.47", GpuDrivers.Name("NVIDIA", "32.0.16.2147"));
            Assert.IsTrue(GpuDrivers.IsInbox("10.0.26100.1"));
            Assert.IsFalse(GpuDrivers.IsInbox("32.0.16.2147"));
        }

        [TestMethod]
        public void TheSetupLogGivesSuccessfulGraphicsInstallsOnly()
        {
            var lines = Install(Pnp, "2026/09/01 10:00:00.000", Display, "32.0.15.7000")
                .Concat(Install(@"USB\VID_046D&PID_C52B\5&1", "2026/09/02 10:00:00.000", Display, "1.0.0.1"))                                   // not a graphics card
                .Concat(Install(@"PCI\VEN_8086&DEV_7A70&SUBSYS_1", "2026/09/03 10:00:00.000", "{4d36e97d-e325-11ce-bfc1-08002be10318}", "10.1.1.1")) // a system device
                .Concat(Install(Pnp, "2026/10/01 10:00:00.000", Display, "32.0.15.7500", "FAILURE(0x00000001)"))                                 // failed
                .Concat(Install(Pnp, "2026/10/02 10:00:00.000", Display, "10.0.26100.1"))                                                        // Microsoft Basic Display Adapter
                .Concat(Install(Pnp, "2026/11/20 18:04:11.123", Display, "32.0.15.8180"))
                .Concat(Install(Pnp, "2026/11/21 09:00:00.000", Display, "32.0.15.8180"));                                                       // the same driver again
            var installs = SetupApiLog.GraphicsInstalls(lines);
            Assert.AreEqual(3, installs.Count);
            Assert.AreEqual(new DateTime(2026, 11, 20, 18, 4, 11, 123), installs[1].Time);
            Assert.AreEqual(Pnp, installs[1].DeviceId);
            CollectionAssert.AreEqual(new[] { "32.0.15.7000", "32.0.15.8180" }, SetupApiLog.VersionChanges(installs).Select(i => i.Version).ToArray());
            Assert.AreEqual(0, SetupApiLog.GraphicsInstalls(null).Count);
        }

        [TestMethod]
        public void FirstSeenKeepsTheFirstDate()
        {
            var store = new Dictionary<string, string>();
            Assert.IsTrue(FirstSeen.Record(store, "bios", "F12", new DateTime(2026, 6, 1, 9, 0, 0)));
            Assert.IsFalse(FirstSeen.Record(store, "bios", "F12", new DateTime(2026, 7, 1)));
            Assert.IsTrue(FirstSeen.Record(store, "bios", " F13e ", new DateTime(2026, 11, 2, 8, 30, 0)));
            Assert.IsFalse(FirstSeen.Record(store, "bios", "", Now));
            Assert.AreEqual("2026-06-01T09:00:00", store["bios|F12"]);
            CollectionAssert.AreEqual(new[] { "F12", "F13e" }, FirstSeen.History(store, "bios").Select(kv => kv.Key).ToArray());
            Assert.AreEqual(0, FirstSeen.History(store, "gpu-10de-2702").Count);
        }

        [TestMethod]
        public void GpuInstallsComeFromTheLogsThenTheInfFileThenFirstSeen()
        {
            var gpu = new GpuState { Name = "NVIDIA GeForce RTX 4080 SUPER", PnpId = Pnp, Version = "32.0.15.8180" };
            var logs = new List<DriverInstall>
            {
                new DriverInstall { Time = new DateTime(2026, 9, 1, 10, 0, 0), DeviceId = Pnp, Version = "32.0.15.7000" },
                new DriverInstall { Time = new DateTime(2026, 11, 20, 18, 4, 0), DeviceId = Pnp, Version = "32.0.15.8180" },
            };
            var list = ChangeHistory.Gpu(gpu, logs, new Dictionary<string, string>());
            Assert.AreEqual(2, list.Count);
            Assert.AreEqual("NVIDIA driver 581.80", list[1].Name);
            Assert.AreEqual("gpu-10de-2702", list[1].Key);
            Assert.IsTrue(list[1].Current);
            Assert.IsFalse(list[0].Current);
            Assert.IsFalse(list[1].Approximate);
            StringAssert.Contains(list[1].Detail, "driver 32.0.15.8180 (581.80)");
            Assert.AreEqual("NVIDIA driver 581.80 installed Nov 20, 18:04", list[1].Describe(Now));
            Assert.AreEqual("Driver", list[1].Marker);

            // The logs were cleared: the .inf file dates the driver in use.
            gpu.InfTime = new DateTime(2026, 11, 20, 18, 3, 0);
            list = ChangeHistory.Gpu(gpu, null, null);
            Assert.AreEqual(1, list.Count);
            Assert.AreEqual(gpu.InfTime, list[0].Time);
            Assert.IsTrue(list[0].Current);

            // No logs and no .inf date: only a version the app saw replace another one counts, dated when it first saw it.
            gpu.InfTime = null;
            var seen = new Dictionary<string, string>();
            FirstSeen.Record(seen, "gpu-10de-2702", "32.0.15.8180", new DateTime(2026, 6, 1));
            Assert.AreEqual(0, ChangeHistory.Gpu(gpu, null, seen).Count, "the first version the app saw was already installed");
            gpu.Version = "32.0.16.2147";
            FirstSeen.Record(seen, "gpu-10de-2702", "32.0.16.2147", new DateTime(2026, 12, 2, 9, 0, 0));
            list = ChangeHistory.Gpu(gpu, null, seen);
            Assert.AreEqual(1, list.Count);
            Assert.IsTrue(list[0].Approximate);
            Assert.IsTrue(list[0].Current);
            Assert.AreEqual("NVIDIA driver 621.47 first seen Dec 2", list[0].Describe(Now));

            Assert.AreEqual(0, ChangeHistory.Gpu(new GpuState { PnpId = Pnp, Version = "10.0.26100.1" }, logs, null).Count, "Windows' own display driver");
        }

        [TestMethod]
        public void ABiosUpdateNeedsTwoVersions()
        {
            var seen = new Dictionary<string, string>();
            FirstSeen.Record(seen, "bios", "F12", new DateTime(2026, 6, 1));
            Assert.AreEqual(0, ChangeHistory.Bios(seen, "F12").Count);
            FirstSeen.Record(seen, "bios", "F13e", new DateTime(2026, 11, 2, 8, 30, 0));
            var list = ChangeHistory.Bios(seen, "F13e");
            Assert.AreEqual(1, list.Count);
            Assert.AreEqual("BIOS F13e", list[0].Name);
            Assert.IsTrue(list[0].Current);
            Assert.IsTrue(list[0].Approximate);
            StringAssert.Contains(list[0].Detail, "(before: F12)");
            Assert.AreEqual("BIOS", list[0].Marker);
            Assert.AreEqual("BIOS F13e first seen Nov 2", list[0].Describe(Now));
            Assert.IsFalse(ChangeHistory.Bios(seen, "F14")[0].Current, "a version the app hasn't recorded yet is in use");
        }

        [TestMethod]
        public void WindowsUpgradesAndUpdates()
        {
            var w = new WindowsState
            {
                InstallDate = new DateTime(2026, 10, 15, 3, 0, 0),
                Now = "Windows 11 Pro 26H2 (build 26300.9974)",
                Upgrades =
                {
                    new KeyValuePair<DateTime, string>(new DateTime(2026, 10, 14, 23, 0, 0), "Windows 11 Pro 25H2 (build 26200)"),
                    new KeyValuePair<DateTime, string>(new DateTime(2025, 10, 1), "Windows 11 Pro 24H2 (build 26100)"),
                },
                Updates =
                {
                    new KeyValuePair<DateTime, string>(new DateTime(2026, 11, 12), "KB5070001"),
                    new KeyValuePair<DateTime, string>(new DateTime(2026, 11, 12), "KB5069999"),
                    new KeyValuePair<DateTime, string>(new DateTime(2026, 12, 3), "KB5071234"),
                },
            };
            var list = ChangeHistory.Windows(w);
            CollectionAssert.AreEqual(list.OrderBy(c => c.Time).ToList(), list, "oldest first");

            var upgrades = list.Where(c => c.Kind == ChangeKind.WindowsUpgrade).ToList();
            Assert.AreEqual(2, upgrades.Count, "the Source OS key next to the install date is the same upgrade");
            var current = upgrades.Single(c => c.Current);
            Assert.AreEqual(w.InstallDate, current.Time);
            StringAssert.Contains(current.Detail, "Before: Windows 11 Pro 25H2 (build 26200).");
            StringAssert.Contains(current.Detail, "Now: Windows 11 Pro 26H2");
            Assert.AreEqual("Windows upgraded Oct 15, 03:00", current.Describe(Now));
            Assert.AreEqual("Windows", current.Marker);

            var updates = list.Where(c => c.Kind == ChangeKind.WindowsUpdate).ToList();
            Assert.AreEqual(2, updates.Count, "one marker per day");
            Assert.AreEqual("Windows updates", updates[0].Name);
            Assert.AreEqual("KB5069999, KB5070001.", updates[0].Detail);
            Assert.AreEqual("Windows updates Nov 12", updates[0].Describe(Now));
            Assert.AreEqual("Windows update", updates[1].Name);
            Assert.AreEqual("Update", updates[1].Marker);
        }

        [TestMethod]
        public void SinceOptionsOfferTheChangesInUseNow()
        {
            var changes = new List<SystemChange>
            {
                Driver(new DateTime(2026, 9, 1), "32.0.15.7000", false),
                Driver(new DateTime(2026, 11, 20, 18, 4, 0), "32.0.15.8180", true),
                new SystemChange { Time = new DateTime(2026, 11, 2), Kind = ChangeKind.Bios, Key = "bios", Name = "BIOS F13e", Current = true, Approximate = true },
                new SystemChange { Time = new DateTime(2026, 10, 15), Kind = ChangeKind.WindowsUpgrade, Key = "windows", Name = "Windows upgrade", Current = true },
                new SystemChange { Time = new DateTime(2026, 12, 3), Kind = ChangeKind.WindowsUpdate, Key = "windows-update", Name = "Windows update", Current = true },
            };
            var options = ChangeHistory.SinceOptions(changes, Now);
            CollectionAssert.AreEqual(new[] { "since:gpu-10de-2702", "since:bios", "since:windows" }, options.Select(o => o.Id).ToArray());
            Assert.AreEqual("Since NVIDIA driver 581.80 (Nov 20)", options[0].Label);
            Assert.AreEqual("Since BIOS F13e (Nov 2)", options[1].Label);
            Assert.AreEqual("Since the last Windows upgrade (Oct 15)", options[2].Label);
            Assert.AreEqual(0, ChangeHistory.SinceOptions(null, Now).Count);
        }

        [TestMethod]
        public void UpdateDatesParseInEveryFormWindowsUses()
        {
            DateTime t;
            Assert.IsTrue(ChangeScanner.ParseInstalledOn("12/6/2026", out t));
            Assert.AreEqual(new DateTime(2026, 12, 6), t);
            Assert.IsTrue(ChangeScanner.ParseInstalledOn("20261206", out t));
            Assert.AreEqual(new DateTime(2026, 12, 6), t);
            Assert.IsTrue(ChangeScanner.ParseInstalledOn(new DateTime(2026, 12, 6, 15, 0, 0).ToFileTime().ToString("X"), out t));
            Assert.AreEqual(new DateTime(2026, 12, 6), t);
            Assert.IsFalse(ChangeScanner.ParseInstalledOn("", out t));
            Assert.IsFalse(ChangeScanner.ParseInstalledOn(null, out t));
        }
    }
}
