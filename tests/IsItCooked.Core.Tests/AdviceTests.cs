// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>Which steps and buttons each finding gets, per GPU, CPU and drive maker.</summary>
    [TestClass]
    public class AdviceTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);

        [TestInitialize]
        public void Init() { System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture; }

        static FindingInputs Pc(string gpu = null, string cpu = null) { return new FindingInputs { Now = Now, BiosDate = Now.AddMonths(-2), GpuVendor = gpu, CpuVendor = cpu }; }
        static CrashEvent Bsod(string summary, int daysAgo = 1) { return new CrashEvent { Time = Now.AddDays(-daysAgo), Category = "BSOD", Source = "Microsoft-Windows-WER-SystemErrorReporting", Id = 1001, Severity = 2, Summary = summary }; }
        static CrashEvent Ev(string category, int id = 0, int severity = 2) { return new CrashEvent { Time = Now.AddDays(-1), Category = category, Source = "test", Id = id, Severity = severity, Summary = category }; }
        static DriveRow Drive(string disk, string kind = "NVMe SSD", string health = "Healthy", string temp = "40 °C")
        {
            return new DriveRow { Letter = "D:", SizeGB = 1000, FreeGB = 500, Health = health, Temp = temp, Disk = disk, Kind = kind, UserWrite = "yes" };
        }

        static Finding Find(FindingInputs x, string area, string titleStart)
        {
            var m = FindingRules.Evaluate(x).Where(f => f.Area == area && f.Title.StartsWith(titleStart)).ToList();
            Assert.AreEqual(1, m.Count, titleStart);
            return m[0];
        }

        static FindingAction Button(Finding f, string label)
        {
            var a = f.Actions.FirstOrDefault(b => b.Label == label);
            Assert.IsNotNull(a, f.Title + ": no \"" + label + "\" button in: " + string.Join(", ", f.Actions.Select(b => b.Label)));
            return a;
        }

        static bool Has(Finding f, string label) { return f.Actions.Any(b => b.Label == label); }

        [TestMethod]
        [DataRow("NVIDIA", "https://www.nvidia.com/")]
        [DataRow("AMD", "https://www.amd.com/")]
        [DataRow("Intel", "https://www.intel.com/")]
        public void GpuCrashesLinkTheDriverOfTheGpuMaker(string vendor, string site)
        {
            var x = Pc(vendor);
            x.Events.Add(Ev("GPU"));
            var g = Find(x, "GPU", "1 GPU crash");
            StringAssert.StartsWith(Button(g, "GPU driver").Target, site);
            Assert.AreEqual(LinkTable.Ddu.Url, Button(g, "DDU").Target);
            Assert.AreEqual("tests/memory", Button(g, "Memory test").Target);
            StringAssert.Contains(g.Steps[0], "DDU");
        }

        [TestMethod]
        public void AnUnknownGpuStillGetsTheSteps()
        {
            var x = Pc(null);
            x.Events.Add(Ev("GPU live dump", 0x1A8, 1));
            var g = Find(x, "GPU", "1 black screen");
            Assert.IsFalse(Has(g, "GPU driver"));
            Assert.IsTrue(Has(g, "DDU"));
            Assert.AreEqual(4, g.Steps.Count);
        }

        [TestMethod]
        [DataRow("nvlddmkm.sys", "NVIDIA", "https://www.nvidia.com/")]
        [DataRow("amdkmdag.sys", "AMD", "https://www.amd.com/")]
        [DataRow("igdkmdn64.sys", "Intel", "https://www.intel.com/")]
        public void ABlueScreenInAGpuDriverLinksThatDriver(string module, string maker, string site)
        {
            var x = Pc("NVIDIA", "AMD");   // the dump wins over the main GPU: a laptop can crash in its other GPU
            x.Events.Add(Bsod("Blue screen 0x7E SYSTEM_THREAD_EXCEPTION_NOT_HANDLED"));
            x.Dumps.Add(new DumpInfo { FileTime = Now.AddDays(-1), BugCheck = 0x1000007E, FaultModule = module, FaultLabel = module + "+0x10" });
            var b = Find(x, "Crashes", "1 blue screen");
            StringAssert.Contains(b.Detail, "points at the " + maker + " driver (" + module + "+0x10)");
            StringAssert.StartsWith(Button(b, "GPU driver").Target, site);
            Assert.IsTrue(Has(b, "DDU"));
            Assert.AreEqual(LinkTable.StopCode(0x7E).Url, b.Actions[0].Target, "the stop code's page comes first");
        }

        [TestMethod]
        public void StorageDriversNamedNvAreNotGpuDrivers()
        {
            Assert.IsNull(Vendors.GpuDriverMaker("nvme.sys"));
            Assert.IsNull(Vendors.GpuDriverMaker("stornvme.sys"));
            Assert.IsNull(Vendors.GpuDriverMaker(null));
            Assert.AreEqual("NVIDIA", Vendors.GpuDriverMaker("NVLDDMKM.SYS"));
        }

        [TestMethod]
        [DataRow("AMD", "https://www.amd.com/")]
        [DataRow("Intel", "https://www.intel.com/")]
        public void ADriverBlueScreenLinksTheChipsetDriverOfTheCpuMaker(string cpu, string site)
        {
            var x = Pc("NVIDIA", cpu);
            x.Events.Add(Bsod("Blue screen 0xD1 DRIVER_IRQL_NOT_LESS_OR_EQUAL"));
            var b = Find(x, "Crashes", "1 blue screen");
            Assert.AreEqual(LinkTable.StopCode(0xD1).Url, Button(b, "Stop code 0xD1").Target);
            StringAssert.StartsWith(Button(b, "Chipset driver").Target, site);
            StringAssert.StartsWith(Button(b, "GPU driver").Target, "https://www.nvidia.com/");
            Assert.IsTrue(Has(b, "Memory test"));
        }

        [TestMethod]
        public void MemoryBlueScreensSuggestMemTest86()
        {
            var x = Pc();
            x.Events.Add(Bsod("Blue screen 0x1A MEMORY_MANAGEMENT"));
            x.Events.Add(Bsod("Blue screen 0x1A MEMORY_MANAGEMENT", 2));
            x.Events.Add(Bsod("Blue screen 0x50 PAGE_FAULT_IN_NONPAGED_AREA", 3));
            var b = Find(x, "Crashes", "3 blue screens");
            CollectionAssert.AreEqual(new[] { "Stop code 0x1A", "Stop code 0x50", "Memory test", "MemTest86+" }, b.Actions.Select(a => a.Label).ToList());
            StringAssert.Contains(b.Steps[0], "EXPO/XMP");
        }

        [TestMethod]
        public void RamAtStockSpeedIsNotToldToTurnOffExpo()
        {
            var x = Pc();
            x.RamAtStock = true;
            x.Events.Add(Bsod("Blue screen 0x1A MEMORY_MANAGEMENT"));
            x.Events.Add(Ev("Hardware"));
            var b = Find(x, "Crashes", "1 blue screen");
            var h = Find(x, "Hardware", "1 hardware error");
            foreach (var f in new[] { b, h })
                Assert.IsFalse(f.Steps.Any(s => s.Contains("EXPO")), f.Title + ": " + string.Join(" ", f.Steps));
            Assert.AreEqual("Run the memory test.", b.Steps[0]);
            Assert.AreEqual("Undo any overclock or undervolt, PBO included.", h.Steps[0]);

            x.Events.Clear();
            x.Events.Add(Bsod("Blue screen 0x124 WHEA_UNCORRECTABLE_ERROR"));
            Assert.AreEqual("Undo any overclock or undervolt, PBO included.", Find(x, "Crashes", "1 blue screen").Steps[0]);

            x.RamAtStock = false;
            StringAssert.Contains(Find(x, "Crashes", "1 blue screen").Steps[0], "EXPO/XMP");
        }

        [TestMethod]
        public void ABlueScreenCardKeepsFourButtons()
        {
            var x = Pc("NVIDIA");
            x.Events.Add(Bsod("Blue screen 0x116 VIDEO_TDR_FAILURE"));
            x.Events.Add(Bsod("Blue screen 0x116 VIDEO_TDR_FAILURE", 2));
            x.Events.Add(Bsod("Blue screen 0x7E SYSTEM_THREAD_EXCEPTION_NOT_HANDLED", 3));
            CollectionAssert.AreEqual(new[] { "Stop code 0x116", "GPU driver", "DDU", "Memory test" }, Find(x, "Crashes", "3 blue screens").Actions.Select(a => a.Label).ToList(),
                "the second stop code's page goes first");

            x.Events.Add(Bsod("Blue screen 0xBE. Possibly related driver: tm.sys.", 4));
            CollectionAssert.AreEqual(new[] { "Stop code 0x116", "GPU driver", "DDU", "Copy command" }, Find(x, "Crashes", "4 blue screens").Actions.Select(a => a.Label).ToList(),
                "the Copy button stays: its command is a step");
        }

        [TestMethod]
        public void HardwareBlueScreensPointAtTheBios()
        {
            var x = Pc();
            x.Events.Add(Bsod("Blue screen 0x124 WHEA_UNCORRECTABLE_ERROR"));
            var b = Find(x, "Crashes", "1 blue screen");
            Assert.AreEqual(PageIds.Drivers, Button(b, "BIOS & drivers").Target);
            Assert.AreEqual("tests/cpu", Button(b, "CPU test").Target);
        }

        [TestMethod]
        public void StorageBlueScreensPointAtTheDrives()
        {
            var x = Pc();
            x.Events.Add(Bsod("Blue screen 0x7A KERNEL_DATA_INPAGE_ERROR"));
            var b = Find(x, "Crashes", "1 blue screen");
            Assert.AreEqual("hardware/storage", Button(b, "Drive details").Target);
            Assert.AreEqual("Back up important files.", b.Steps[0]);
        }

        [TestMethod]
        public void StopCodesComeFromTheDumpsWhenTheLogHasNone()
        {
            var x = Pc();
            x.Events.Add(Bsod("The computer has rebooted from a bugcheck."));
            x.Dumps.Add(new DumpInfo { FileTime = Now.AddDays(-1), BugCheck = 0x133 });
            Assert.IsTrue(Has(Find(x, "Crashes", "1 blue screen"), "Stop code 0x133"));
        }

        [TestMethod]
        public void NoStopCodeAtAllLinksTheList()
        {
            var x = Pc();
            x.Events.Add(Bsod("The computer has rebooted from a bugcheck."));
            Assert.AreEqual(LinkTable.StopCodes.Url, Button(Find(x, "Crashes", "1 blue screen"), "Stop codes").Target);
        }

        [TestMethod]
        public void AtMostTwoStopCodesAndFlagBitsCountAsTheSameCode()
        {
            var x = Pc();
            x.Events.Add(Bsod("0x1000007e"));
            x.Events.Add(Bsod("0x0000007e", 2));
            x.Events.Add(Bsod("Blue screen 0x3B SYSTEM_SERVICE_EXCEPTION", 3));
            x.Events.Add(Bsod("Blue screen 0x133 DPC_WATCHDOG_VIOLATION", 4));
            var codes = Find(x, "Crashes", "4 blue screens").Actions.Where(a => a.Label.StartsWith("Stop code")).Select(a => a.Label).ToList();
            Assert.AreEqual(2, codes.Count);
            Assert.AreEqual("Stop code 0x7E", codes[0], "the commonest first");
        }

        [TestMethod]
        [DataRow("Disk 0: Samsung SSD 980 PRO 1TB (fw 5B2QGXA7)", "Samsung Magician")]
        [DataRow("Disk 0: SAMSUNG MZVL2512HCJQ-00B00 (fw GXA7801Q)", "Samsung Magician")]
        [DataRow("Disk 0: WD_BLACK SN850X 2000GB (fw 620311WD)", "SanDisk Dashboard")]
        [DataRow("Disk 0: WDC WDS100T2B0A-00SM50 (fw 401020WD)", "SanDisk Dashboard")]
        [DataRow("Disk 0: SanDisk SSD PLUS 1000GB (fw UH4500RL)", "SanDisk Dashboard")]
        [DataRow("Disk 0: CT1000MX500SSD1 (fw M3CR046)", "Storage Executive")]
        [DataRow("Disk 0: Crucial P5 Plus 1TB (fw P7CR403)", "Storage Executive")]
        [DataRow("Disk 0: KINGSTON SNV2S1000G (fw SBM02103)", "Kingston SSD Manager")]
        [DataRow("Disk 0: ST2000DM008-2FR102 (fw 0001)", "SeaTools")]
        [DataRow("Disk 0: Seagate FireCuda 530 ZP2000GM30013 (fw SU6SM003)", "SeaTools")]
        [DataRow("Disk 0: SHPP41-2000GM (fw 51060A20)", "Drive Manager")]
        [DataRow("Disk 0: SK hynix PC801 HFS512GEJ9X101N (fw 51001141)", "Drive Manager")]
        [DataRow("Disk 0: SOLIDIGM SSDPFKNU010TZ (fw 002C)", "Solidigm Storage Tool")]
        [DataRow("Disk 0: INTEL SSDPEKNW010T8 (fw 004C)", "Solidigm Storage Tool")]
        [DataRow("Disk 0: KIOXIA-EXCERIA PLUS G3 SSD (fw ECFA1101)", "SSD Utility")]
        public void ADriveWarningLinksItsMakersTool(string disk, string tool)
        {
            var x = Pc();
            x.Drives.Add(Drive(disk, health: "Warning"));
            var d = Find(x, "Drives", "D: warning");
            Assert.AreEqual(LinkTable.DriveTool(disk).Url, Button(d, tool).Target);
            Assert.AreEqual("Check it with " + tool + ".", d.Steps[1]);
            Assert.AreEqual("hardware/storage", Button(d, "Drive details").Target);
        }

        [TestMethod]
        [DataRow("Disk 0: WDC WD10EZEX-08WN4A0 (fw 01.01A01)")]   // a WD hard drive: no maker tool for those
        [DataRow("Disk 0: TOSHIBA DT01ACA100 (fw MS2OA750)")]
        [DataRow("Disk 0: Msft Virtual Disk (fw 1.0)")]
        [DataRow(null)]
        public void AnUnknownMakerGetsTheDriveDetailsOnly(string disk)
        {
            var x = Pc();
            x.Drives.Add(Drive(disk, health: "Warning"));
            var d = Find(x, "Drives", "D: warning");
            CollectionAssert.AreEqual(new[] { "Drive details" }, d.Actions.Select(a => a.Label).ToList());
            Assert.AreEqual("Check its details.", d.Steps[1]);
        }

        [TestMethod]
        public void AHotNvmeDriveGetsAHeatsinkAndItsFirmwareTool()
        {
            var x = Pc();
            x.Drives.Add(Drive("Disk 0: KINGSTON SFYRD2000G (fw EIFK31.6)", temp: "72 °C"));
            var h = Find(x, "Drives", "D: hot");
            CollectionAssert.Contains(h.Steps, "Fit a heatsink to the SSD.");
            CollectionAssert.Contains(h.Steps, "Update its firmware with Kingston SSD Manager.");
            Assert.IsTrue(Has(h, "Kingston SSD Manager"));

            x.Drives[0] = Drive("Disk 0: ST4000DM004-2U9104 (fw 0001)", kind: "SATA HDD", temp: "66 °C");
            Assert.IsFalse(Find(x, "Drives", "D: hot").Steps.Any(s => s.Contains("heatsink")), "hard drives don't take heatsinks");
        }

        [TestMethod]
        public void BiosAndIntegratedGraphicsOpenTheBiosAndDriversPage()
        {
            var x = Pc();
            x.BiosDate = Now.AddYears(-1);
            x.HasIgpu = true;
            Assert.AreEqual("drivers", Button(Find(x, "Firmware", "Old BIOS"), "BIOS & drivers").Target);
            Assert.AreEqual("drivers", Button(Find(x, "GPU", "Integrated graphics on"), "BIOS & drivers").Target);
        }

        [TestMethod]
        public void HardwareAndDiskErrorsOpenTheErrorList()
        {
            var x = Pc();
            x.Events.Add(Ev("Hardware")); x.Events.Add(Ev("Disk"));
            Assert.AreEqual(PageIds.Crashes, Button(Find(x, "Hardware", "1 hardware error"), "Show errors").Target);
            Assert.AreEqual(PageIds.Crashes, Button(Find(x, "Drives", "1 disk warning"), "Show errors").Target);
        }

        [TestMethod]
        public void TheMainGpuIsTheCard()
        {
            Assert.AreEqual("NVIDIA", Vendors.Gpu(new[] { "AMD Radeon(TM) Graphics", "NVIDIA GeForce RTX 4070" }));
            Assert.AreEqual("AMD", Vendors.Gpu(new[] { "Intel(R) UHD Graphics 770", "AMD Radeon RX 7800 XT" }));
            Assert.AreEqual("Intel", Vendors.Gpu(new[] { "AMD Radeon(TM) 780M Graphics", "Intel(R) Arc(TM) B580 Graphics" }));
            Assert.AreEqual("AMD", Vendors.Gpu(new[] { "AMD Radeon(TM) Vega 8 Graphics" }), "only built-in graphics: still the driver to update");
            Assert.AreEqual("Intel", Vendors.Gpu(new[] { "Microsoft Basic Display Adapter", "Intel(R) Iris(R) Xe Graphics" }));
            Assert.IsNull(Vendors.Gpu(new[] { "Microsoft Basic Display Adapter", "Parsec Virtual Display Adapter" }));
            Assert.IsNull(Vendors.Gpu(null));
        }

        [TestMethod]
        public void CpuMakers()
        {
            Assert.AreEqual("AMD", Vendors.Cpu("AMD Ryzen 7 7800X3D 8-Core Processor"));
            Assert.AreEqual("Intel", Vendors.Cpu("13th Gen Intel(R) Core(TM) i7-13700K"));
            Assert.AreEqual("Intel", Vendors.Cpu("Intel(R) Core(TM) Ultra 7 265K"));
            Assert.IsNull(Vendors.Cpu("Snapdragon(R) X Elite - X1E80100 - Qualcomm(R) Oryon(TM) CPU"));
            Assert.IsNull(Vendors.Cpu(null));
        }
    }
}
