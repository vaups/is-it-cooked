// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class PcIdentityTests
    {
        [TestMethod]
        public void ASelfBuiltDesktopIsItsBoard()
        {
            var pc = new PcIdentity
            {
                BoardMaker = "Gigabyte Technology Co., Ltd.", BoardProduct = "X870 AORUS ELITE WIFI7 ICE",
                SystemMaker = "Gigabyte Technology Co., Ltd.", SystemModel = "X870 AORUS ELITE WIFI7 ICE",
                ChassisTypes = new[] { 3 }, PcSystemType = 1, CpuMaker = "AuthenticAMD",
            };
            Assert.IsFalse(pc.IsLaptop);
            Assert.IsFalse(pc.IsOem);
            Assert.IsFalse(pc.IsVirtual);
            Assert.AreEqual("Gigabyte", pc.Vendor);
            Assert.AreEqual("AMD", pc.Platform);
            Assert.AreEqual("X870 AORUS ELITE WIFI7 ICE", pc.ModelName);
            Assert.AreEqual("Gigabyte X870 AORUS ELITE WIFI7 ICE", pc.Name);
        }

        [TestMethod]
        public void MsisBoardCodeIsLeftOut()
        {
            var pc = new PcIdentity
            {
                BoardMaker = "Micro-Star International Co., Ltd.", BoardProduct = "MAG B550 TOMAHAWK (MS-7C91)",
                SystemMaker = "Micro-Star International Co., Ltd.", SystemModel = "MS-7C91", ChassisTypes = new[] { 3 }, PcSystemType = 1,
            };
            Assert.IsFalse(pc.IsOem);
            Assert.AreEqual("MSI MAG B550 TOMAHAWK", pc.Name);
        }

        [TestMethod]
        public void ALenovoLaptopIsItsModel()
        {
            var pc = new PcIdentity
            {
                SystemMaker = "LENOVO", SystemModel = "21HMCTO1WW", SystemFamily = "ThinkPad X1 Carbon Gen 11", ProductVersion = "ThinkPad X1 Carbon Gen 11",
                BoardMaker = "LENOVO", BoardProduct = "21HMCTO1WW", ChassisTypes = new[] { 10 }, PcSystemType = 2, CpuMaker = "GenuineIntel",
            };
            Assert.IsTrue(pc.IsLaptop);
            Assert.IsTrue(pc.IsOem);
            Assert.AreEqual("Lenovo", pc.Vendor);
            Assert.AreEqual("Intel", pc.Platform);
            Assert.AreEqual("ThinkPad X1 Carbon Gen 11", pc.ModelName);
            Assert.AreEqual("Lenovo ThinkPad X1 Carbon Gen 11", pc.Name);

            // An older Lenovo with only the family.
            pc.ProductVersion = "";
            pc.SystemFamily = "ThinkPad T14 Gen 2a";
            Assert.AreEqual("Lenovo ThinkPad T14 Gen 2a", pc.Name);
        }

        [TestMethod]
        public void APrebuiltDesktopIsItsModel()
        {
            var pc = new PcIdentity
            {
                SystemMaker = "Dell Inc.", SystemModel = "OptiPlex 7090", BoardMaker = "Dell Inc.", BoardProduct = "0J37VM",
                ChassisTypes = new[] { 3 }, PcSystemType = 1,
            };
            Assert.IsFalse(pc.IsLaptop);
            Assert.IsTrue(pc.IsOem);
            Assert.AreEqual("Dell", pc.Vendor);
            Assert.AreEqual("Dell OptiPlex 7090", pc.Name);
        }

        [TestMethod]
        public void LaptopNamesDontRepeat()
        {
            var asus = new PcIdentity
            {
                SystemMaker = "ASUSTeK COMPUTER INC.", SystemModel = "ROG Zephyrus G14 GA402RJ_GA402RJ", BoardMaker = "ASUSTeK COMPUTER INC.",
                BoardProduct = "GA402RJ", ChassisTypes = new[] { 10 },
            };
            Assert.AreEqual("ASUS ROG Zephyrus G14 GA402RJ", asus.Name);
            // An underscore that isn't a repeat stays.
            asus.SystemModel = "Vivobook_ASUSLaptop X515EA_X515EA";
            Assert.AreEqual("ASUS Vivobook_ASUSLaptop X515EA", asus.Name);

            // HP's model already starts with the maker.
            var hp = new PcIdentity { SystemMaker = "HP", SystemModel = "HP Pavilion Laptop 15-eg0xxx", BoardMaker = "HP", BoardProduct = "88D2", PcSystemType = 2 };
            Assert.AreEqual("HP Pavilion Laptop 15-eg0xxx", hp.Name);
        }

        [TestMethod]
        public void MakersWithoutASupportPageStillGetAName()
        {
            var surface = new PcIdentity { SystemMaker = "Microsoft Corporation", SystemModel = "Surface Laptop 5", BoardMaker = "Microsoft Corporation", BoardProduct = "Surface Laptop 5", ChassisTypes = new[] { 9 } };
            Assert.IsTrue(surface.IsOem);
            Assert.IsNull(surface.Vendor);
            Assert.AreEqual("Microsoft Surface Laptop 5", surface.Name);

            var biostar = new PcIdentity { BoardMaker = "BIOSTAR Group", BoardProduct = "B550MH", ChassisTypes = new[] { 3 } };
            Assert.IsFalse(biostar.IsOem);
            Assert.AreEqual("BIOSTAR Group B550MH", biostar.Name);
            Assert.AreEqual("Gigabyte", PcIdentity.ShortMaker("Gigabyte Technology Co., Ltd."));
            Assert.AreEqual("Micro-Star", PcIdentity.ShortMaker("Micro-Star International Co., Ltd."));
        }

        [TestMethod]
        public void VirtualMachinesAreRecognised()
        {
            var hyperV = new PcIdentity { SystemMaker = "Microsoft Corporation", SystemModel = "Virtual Machine", BoardMaker = "Microsoft Corporation", BoardProduct = "Virtual Machine" };
            Assert.IsTrue(hyperV.IsVirtual);
            Assert.IsNull(hyperV.Vendor);
            Assert.IsTrue(PcIdentity.IsVirtualMachine("VMware, Inc.", "VMware7,1"));
            Assert.IsTrue(PcIdentity.IsVirtualMachine("innotek GmbH", "VirtualBox"));
            Assert.IsTrue(PcIdentity.IsVirtualMachine("QEMU", "Standard PC (Q35 + ICH9, 2009)"));
            Assert.IsFalse(PcIdentity.IsVirtualMachine("Dell Inc.", "XPS 15 9530"));
            Assert.IsFalse(PcIdentity.IsVirtualMachine("Gigabyte Technology Co., Ltd.", "X870 AORUS ELITE WIFI7 ICE"));
        }

        [TestMethod]
        public void PlaceholdersAndMissingValuesAreEmpty()
        {
            foreach (var s in new[] { "Default string", "To be filled by O.E.M.", "System Product Name", "x.x", "Not Applicable", "0", "  ", "", null })
            {
                Assert.IsTrue(PcIdentity.IsPlaceholder(s), s ?? "null");
                Assert.AreEqual("", PcIdentity.Clean(s), s ?? "null");
            }
            Assert.IsFalse(PcIdentity.IsPlaceholder("1.0"));
            Assert.AreEqual("ROG STRIX B650E-F GAMING WIFI", PcIdentity.Clean("  ROG STRIX   B650E-F GAMING WIFI "));

            // Nothing known: nothing to name, no page, no crash.
            var none = new PcIdentity();
            Assert.IsFalse(none.IsOem);
            Assert.IsNull(none.Vendor);
            Assert.IsNull(none.Platform);
            Assert.AreEqual("", none.Name);
        }

        [TestMethod]
        public void ChassisTellsLaptopsApart()
        {
            Assert.IsFalse(PcIdentity.IsLaptopChassis(new[] { 3 }, 1));
            Assert.IsFalse(PcIdentity.IsLaptopChassis(null, 0));
            Assert.IsTrue(PcIdentity.IsLaptopChassis(new[] { 10 }, 1));
            Assert.IsTrue(PcIdentity.IsLaptopChassis(new[] { 31 }, 0));
            Assert.IsTrue(PcIdentity.IsLaptopChassis(new[] { 3 }, 2));
        }

        [TestMethod]
        public void WmiDatesAreTheirDay()
        {
            Assert.AreEqual(new DateTime(2026, 11, 28), PcIdentity.ParseWmiDate("20261128000000.000000-000"));
            Assert.AreEqual(new DateTime(2026, 11, 28), PcIdentity.ParseWmiDate("20261128000000.000000+060"));
            Assert.IsNull(PcIdentity.ParseWmiDate(""));
            Assert.IsNull(PcIdentity.ParseWmiDate(null));
            Assert.IsNull(PcIdentity.ParseWmiDate("garbage!"));
            Assert.IsNull(PcIdentity.ParseWmiDate("19700101000000.000000+000"));
        }

        [TestMethod]
        public void TheChipsetDriverIsAmdsOrIntelsOwn()
        {
            var drivers = new List<SignedDriver>
            {
                new SignedDriver { Device = "PCI standard host CPU bridge", Version = "10.0.26100.1", Provider = "Microsoft", HardwareId = @"PCI\VEN_1022&DEV_14D8&SUBSYS_00000000", Date = new DateTime(2006, 6, 21) },
                new SignedDriver { Device = "AMD GPIO Controller", Version = "2.2.0.130", Provider = "Advanced Micro Devices, Inc", HardwareId = @"ACPI\AMDI0030", Date = new DateTime(2025, 1, 1) },
                new SignedDriver { Device = "AMD PCI", Version = "1.0.0.90", Provider = "Advanced Micro Devices, Inc.", HardwareId = @"PCI\VEN_1022&DEV_14DA", Date = new DateTime(2025, 6, 1) },
                new SignedDriver { Device = "AMD SMBus", Version = " 5.12.0.44 ", Provider = "Advanced Micro Devices, Inc.", HardwareId = @"PCI\VEN_1022&DEV_790B&REV_71", Date = new DateTime(2025, 3, 10) },
                null,
            };
            var chipset = PcIdentity.PickChipset(drivers);
            Assert.AreEqual("AMD SMBus", chipset.Device);
            Assert.AreEqual("AMD", chipset.Vendor);
            Assert.AreEqual("5.12.0.44", chipset.Version);
            Assert.AreEqual(new DateTime(2025, 3, 10), chipset.Date);

            Assert.IsNull(PcIdentity.PickChipset(drivers.GetRange(0, 2)));
            Assert.IsNull(PcIdentity.PickChipset(null));
            Assert.AreEqual("Intel", PcIdentity.PciVendor(@"pci\ven_8086&dev_7a23"));
            Assert.AreEqual("", PcIdentity.PciVendor(@"ACPI\INT34C5"));
        }

        [TestMethod]
        public void TheChipsetVersionIsThePackages()
        {
            var smbus = new DriverInfo { Device = "AMD SMBUS", Vendor = "AMD", Version = "2.0.0.25", Date = new DateTime(2025, 11, 20) };
            var apps = new List<InstalledApp>
            {
                new InstalledApp { Name = "AMD Ryzen Master", Version = "3.0.2.5029" },
                new InstalledApp { Name = "AMD Interface Driver", Version = "2.0.0.25" },
                new InstalledApp { Name = "AMD_Chipset_Drivers", Version = "7.12.04.858" },
                new InstalledApp { Name = "AMD Chipset Software", Version = " 7.12.04.858 " },
                new InstalledApp { Name = "Intel(R) Chipset Device Software", Version = "10.1.19444.8378" },
                null,
            };
            var amd = PcIdentity.WithPackage(smbus, apps);
            Assert.AreEqual("7.12.04.858", amd.Version);
            Assert.AreEqual("AMD Chipset Software", amd.Device);
            Assert.AreEqual("AMD", amd.Vendor);
            Assert.AreEqual(new DateTime(2025, 11, 20), amd.Date);

            // The newest, when an older one was left behind.
            apps.Add(new InstalledApp { Name = "AMD Chipset Software", Version = "8.09.10.2141" });
            Assert.AreEqual("8.09.10.2141", PcIdentity.WithPackage(smbus, apps).Version);

            var intelSmbus = new DriverInfo { Device = "Intel(R) SMBus - 7A23", Vendor = "Intel", Version = "10.1.47.7" };
            var intel = PcIdentity.WithPackage(intelSmbus, apps);
            Assert.AreEqual("10.1.19444.8378", intel.Version);
            Assert.AreEqual("Intel Chipset Device Software", intel.Device);
            Assert.AreEqual("10.0.27.1", PcIdentity.WithPackage(intelSmbus, new[] { new InstalledApp { Name = "Intel® Chipset Device Software", Version = "10.0.27.1" } }).Version);

            // Only the chipset maker's own package; without one, the driver as it is.
            Assert.AreSame(smbus, PcIdentity.WithPackage(smbus, new[] { apps[0], apps[1], apps[4] }));
            Assert.AreSame(smbus, PcIdentity.WithPackage(smbus, new[] { new InstalledApp { Name = "AMD Chipset Software", Version = " " } }));
            Assert.AreSame(smbus, PcIdentity.WithPackage(smbus, null));
            Assert.IsNull(PcIdentity.WithPackage(null, apps));
        }

        [TestMethod]
        public void GraphicsCardsComeFromThePciBus()
        {
            var nvidia = PcIdentity.GpuFrom("NVIDIA GeForce RTX 4080 SUPER", "32.0.15.6614", "20241025000000.000000-000", @"PCI\VEN_10DE&DEV_2702&SUBSYS_51B21458&REV_A1\4&1234");
            Assert.AreEqual("NVIDIA", nvidia.Vendor);
            Assert.AreEqual("566.14", nvidia.FriendlyVersion);
            Assert.AreEqual(new DateTime(2024, 10, 25), nvidia.Date);

            var other = PcIdentity.GpuFrom("Some GPU", "1.2.3", "", @"PCI\VEN_1AB8&DEV_0010");
            Assert.AreEqual("", other.Vendor);
            Assert.IsNull(other.Date);

            Assert.IsNull(PcIdentity.GpuFrom("Microsoft Remote Display Adapter", "10.0.26100.1", "", @"SWD\REMOTEDISPLAYENUM\RDPIDD_INDIRECTDISPLAY"));
            Assert.IsNull(PcIdentity.GpuFrom("Microsoft Basic Display Adapter", "10.0.26100.1", "", @"ROOT\BASICDISPLAY\0000"));
            Assert.IsNull(PcIdentity.GpuFrom("", "", "", null));
        }
    }
}
