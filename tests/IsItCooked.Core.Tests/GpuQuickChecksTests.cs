// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class GpuQuickChecksTests
    {
        static GpuAdapter Rtx(int width = 16, int max = 16)
        {
            return new GpuAdapter
            {
                Name = "NVIDIA GeForce RTX 4080 SUPER", VendorId = GpuKinds.Nvidia, DeviceId = 0x2702, Kind = GpuKind.Card, Screens = 1, Bus = 1,
                LinkGen = 4, LinkWidth = width, MaxLinkGen = 4, MaxLinkWidth = max,
                NvmlLinkGen = 1, NvmlLinkWidth = width, NvmlMaxLinkGen = 4, NvmlMaxLinkWidth = max,
                Load = 3, PowerLimitW = 320, DefaultPowerLimitW = 320,
            };
        }

        static GpuAdapter Igpu(int screens = 0)
        {
            return new GpuAdapter { Name = "AMD Radeon(TM) Graphics", VendorId = GpuKinds.Amd, DeviceId = 0x164E, Kind = GpuKind.Integrated, Screens = screens };
        }

        static GpuQuickInputs Desktop(params GpuAdapter[] a) { return new GpuQuickInputs { Adapters = a.ToList() }; }

        static List<Finding> Run(GpuQuickInputs x) { return GpuQuickChecks.Evaluate(x); }

        /// <summary>The numbered steps, as one line.</summary>
        static string Steps(Finding f) { return string.Join(" ", f.Steps.ToArray()); }

        [TestMethod]
        public void HealthyGamingPcIsQuiet()
        {
            Assert.AreEqual(0, Run(Desktop(Rtx(), Igpu())).Count);
            Assert.AreEqual(0, Run(null).Count);
            Assert.AreEqual(0, Run(new GpuQuickInputs()).Count);
        }

        [TestMethod]
        public void ScreenOnTheMotherboard()
        {
            var card = Rtx(); card.Screens = 0;
            var f = Run(Desktop(card, Igpu(1))).Single();
            Assert.AreEqual(2, f.Level);
            Assert.AreEqual("GPU", f.Area);
            Assert.AreEqual("Screen on motherboard", f.Title);
            StringAssert.Contains(f.Detail, "built-in graphics");
            StringAssert.Contains(Steps(f), "Plug it into the graphics card");

            Assert.AreEqual("2 screens on motherboard", Run(Desktop(card, Igpu(2))).Single().Title);
        }

        [TestMethod]
        public void ScreenOnTheMotherboardStaysQuiet()
        {
            Assert.AreEqual(0, Run(Desktop(Rtx(), Igpu(1))).Count, "one screen on the card is enough");
            Assert.AreEqual(0, Run(Desktop(Igpu(1))).Count, "no graphics card");
            var card = Rtx(); card.Screens = 0;
            var laptop = Desktop(card, Igpu(1)); laptop.IsLaptop = true;
            Assert.AreEqual(0, Run(laptop).Count, "laptops drive the screen from the processor");
            var vm = Desktop(card, new GpuAdapter { Name = "VMware SVGA 3D", VendorId = 0x15AD, Kind = GpuKind.Other, Screens = 1 });
            Assert.AreEqual(0, Run(vm).Count, "only the processor's graphics count as the motherboard");
        }

        [TestMethod]
        public void CardInASlowSlot()
        {
            var f = Run(Desktop(Rtx(8, 16))).Single();
            Assert.AreEqual(2, f.Level);
            Assert.AreEqual("GPU at x8 (can do x16)", f.Title);
            StringAssert.Contains(f.Detail, "8 of its 16 data lanes");
            StringAssert.Contains(Steps(f), "top long slot");
            StringAssert.Contains(Steps(f), "riser cable");

            var four = Rtx(4, 16); four.NvmlMaxLinkWidth = 16;
            Assert.AreEqual("GPU at x4 (can do x16)", Run(Desktop(four)).Single().Title);

            var liveOnly = Rtx(); liveOnly.NvmlLinkWidth = 8;   // Windows read x16 at boot, NVML sees x8 now
            Assert.AreEqual("GPU at x8 (can do x16)", Run(Desktop(liveOnly)).Single().Title);

            var arc = new GpuAdapter { Name = "Intel(R) Arc(TM) B580 Graphics", VendorId = GpuKinds.Intel, DeviceId = 0xE20B, Kind = GpuKind.Card, Screens = 1, LinkWidth = 8, MaxLinkWidth = 16 };
            Assert.AreEqual("GPU at x8 (can do x16)", Run(Desktop(arc)).Single().Title, "any vendor but AMD");
        }

        [TestMethod]
        public void CardInASmallSlotIsToldToMove()
        {
            // NVML's maximum is the smaller of card and slot: a x16 card in a chipset slot wired x4 reports 4.
            var chipset = Rtx(4, 16); chipset.NvmlMaxLinkWidth = 4;
            var f = Run(Desktop(chipset)).Single();
            Assert.AreEqual("GPU at x4 (can do x16)", f.Title);
            Assert.AreEqual("It's in a slot with only 4 of its 16 data lanes.", f.Detail);
            CollectionAssert.AreEqual(new[] { "Move it to the top long slot." }, f.Steps);

            var port = Rtx(4, 16); port.NvmlMaxLinkWidth = 0; port.SlotMaxWidth = 4;   // Windows read the slot from the port above
            StringAssert.Contains(Steps(Run(Desktop(port)).Single()), "Move it to the top long slot");

            var x1 = Rtx(1, 16); x1.NvmlMaxLinkWidth = 1;
            Assert.AreEqual("GPU at x1 (can do x16)", Run(Desktop(x1)).Single().Title);
        }

        [TestMethod]
        public void CardSlowerThanItsSlotIsToldToReseat()
        {
            var x16Slot = Rtx(8, 16); x16Slot.SlotMaxWidth = 16;
            var f = Run(Desktop(x16Slot)).Single();
            Assert.AreEqual("GPU at x8 (can do x16)", f.Title);
            StringAssert.Contains(Steps(f), "Push it all the way in");
            StringAssert.Contains(Steps(f), "riser cable");

            var unknown = Rtx(8, 16); unknown.NvmlMaxLinkWidth = 0;   // slot unknown
            StringAssert.Contains(Steps(Run(Desktop(unknown)).Single()), "Push it all the way in");

            var x8Slot = Rtx(4, 16); x8Slot.SlotMaxWidth = 8;   // the slot gives 8, the card uses 4
            StringAssert.Contains(Steps(Run(Desktop(x8Slot)).Single()), "Push it all the way in");
        }

        [TestMethod]
        public void CardInASlowSlotStaysQuiet()
        {
            Assert.AreEqual(0, Run(Desktop(Rtx(16, 16))).Count, "x16 of x16");
            Assert.AreEqual(0, Run(Desktop(Rtx(8, 8))).Count, "a x8 card");

            var x8Top = Rtx(8, 16); x8Top.NvmlMaxLinkWidth = 8;
            Assert.AreEqual(0, Run(Desktop(x8Top)).Count, "x8 in a x8 slot: nowhere better to go");
            var x8Port = Rtx(8, 16); x8Port.NvmlMaxLinkWidth = 0; x8Port.SlotMaxWidth = 8;
            Assert.AreEqual(0, Run(Desktop(x8Port)).Count, "x8 slot, read from the port above");

            var amd = new GpuAdapter { Name = "AMD Radeon RX 7900 XTX", VendorId = GpuKinds.Amd, Kind = GpuKind.Card, Screens = 1, LinkWidth = 2, MaxLinkWidth = 16 };
            Assert.AreEqual(0, Run(Desktop(amd)).Count, "AMD cards drop lanes at idle");

            var laptop = Desktop(Rtx(8, 16)); laptop.IsLaptop = true;
            Assert.AreEqual(0, Run(laptop).Count, "laptops");

            var busy = Rtx(8, 16); busy.Load = 95;
            Assert.AreEqual(0, Run(Desktop(busy)).Count, "only checked while idle");

            var unknown = Rtx(0, 16); unknown.NvmlLinkWidth = 0;
            Assert.AreEqual(0, Run(Desktop(unknown)).Count, "width unknown");

            var igpu = Igpu(1); igpu.LinkWidth = 1; igpu.MaxLinkWidth = 16;
            Assert.AreEqual(0, Run(Desktop(Rtx(), igpu)).Count, "built-in graphics aren't in a slot");
        }

        [TestMethod]
        public void LaptopOnBattery()
        {
            var x = Desktop(Rtx(), Igpu(1)); x.IsLaptop = true; x.OnBattery = true;
            var f = Run(x).Single();
            Assert.AreEqual(2, f.Level, "the first thing to fix when games run slowly");
            Assert.AreEqual("On battery", f.Title);
            StringAssert.Contains(f.Detail, "without the charger");
        }

        [TestMethod]
        public void LaptopOnBatteryStaysQuiet()
        {
            var charger = Desktop(Rtx(), Igpu(1)); charger.IsLaptop = true;
            Assert.AreEqual(0, Run(charger).Count, "on the charger");
            var noCard = Desktop(Igpu(1)); noCard.IsLaptop = true; noCard.OnBattery = true;
            Assert.AreEqual(0, Run(noCard).Count, "no graphics card");
        }

        [TestMethod]
        public void PowerLimitTurnedDown()
        {
            var card = Rtx(); card.PowerLimitW = 224;
            var f = Run(Desktop(card)).Single();
            Assert.AreEqual(2, f.Level);
            Assert.AreEqual("Power limit 70%", f.Title);
            StringAssert.Contains(f.Detail, "224 W instead of the normal 320 W");
            StringAssert.Contains(Steps(f), "back to 100%");
        }

        [TestMethod]
        public void PowerLimitStaysQuiet()
        {
            var near = Rtx(); near.PowerLimitW = 313.6;   // 98%
            Assert.AreEqual(0, Run(Desktop(near)).Count, "98%");
            var raised = Rtx(); raised.PowerLimitW = 352;
            Assert.AreEqual(0, Run(Desktop(raised)).Count, "raised above the default");
            var unknown = Rtx(); unknown.DefaultPowerLimitW = 0; unknown.PowerLimitW = 100;
            Assert.AreEqual(0, Run(Desktop(unknown)).Count, "default unknown");
            var laptop = Rtx(); laptop.PowerLimitW = 60; laptop.DefaultPowerLimitW = 115;
            var x = Desktop(laptop); x.IsLaptop = true;
            Assert.AreEqual(0, Run(x).Count, "laptops set their own limit");
            var amd = new GpuAdapter { Name = "AMD Radeon RX 7900 XTX", VendorId = GpuKinds.Amd, Kind = GpuKind.Card, Screens = 1, PowerLimitW = 100, DefaultPowerLimitW = 300 };
            Assert.AreEqual(0, Run(Desktop(amd)).Count, "NVIDIA only");
        }

        [TestMethod]
        public void WorstFindingFirst()
        {
            var card = Rtx(8, 16); card.Screens = 0; card.PowerLimitW = 160;
            var f = Run(Desktop(card, Igpu(1)));
            CollectionAssert.AreEqual(new[] { "Screen on motherboard", "GPU at x8 (can do x16)", "Power limit 50%" }, f.Select(x => x.Title).ToArray());
        }

        [TestMethod]
        public void CardsAndBuiltInGraphicsAreToldApart()
        {
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Nvidia, 0x2702, "NVIDIA GeForce RTX 4080 SUPER"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Nvidia, 0x2702, "Microsoft Basic Display Adapter"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Intel, 0x56A0, "Intel(R) Arc(TM) A770 Graphics"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Intel, 0xE20B, "Intel(R) Arc(TM) B580 Graphics"));
            Assert.AreEqual(GpuKind.Integrated, GpuKinds.Classify(GpuKinds.Intel, 0x7D55, "Intel(R) Arc(TM) Graphics"));
            Assert.AreEqual(GpuKind.Integrated, GpuKinds.Classify(GpuKinds.Intel, 0xA780, "Intel(R) UHD Graphics 770"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Intel, 0, "Intel(R) Arc(TM) Pro A60 Graphics"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Intel, 0, "Intel(R) Arc(TM) A370M Graphics"));
            Assert.AreEqual(GpuKind.Integrated, GpuKinds.Classify(GpuKinds.Intel, 0, "Intel(R) Arc(TM) 140V GPU"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Amd, 0x744C, "AMD Radeon RX 7900 XTX"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Amd, 0, "AMD Radeon Pro W7900"));
            Assert.AreEqual(GpuKind.Card, GpuKinds.Classify(GpuKinds.Amd, 0, "AMD Radeon R9 390 Series"));
            Assert.AreEqual(GpuKind.Integrated, GpuKinds.Classify(GpuKinds.Amd, 0x164E, "AMD Radeon(TM) Graphics"));
            Assert.AreEqual(GpuKind.Integrated, GpuKinds.Classify(GpuKinds.Amd, 0x15BF, "AMD Radeon 780M Graphics"));
            Assert.AreEqual(GpuKind.Integrated, GpuKinds.Classify(GpuKinds.Amd, 0x15D8, "AMD Radeon(TM) RX Vega 11 Graphics"));
            Assert.AreEqual(GpuKind.Integrated, GpuKinds.Classify(GpuKinds.Amd, 0x1304, "AMD Radeon R7 Graphics"));
            Assert.AreEqual(GpuKind.Other, GpuKinds.Classify(0x1A03, 0x2000, "ASPEED Graphics Family"));
            Assert.AreEqual(GpuKind.Other, GpuKinds.Classify(0x1414, 0x008E, "Microsoft Hyper-V Video"));
        }

        [TestMethod]
        public void ScreensAreCountedPerAdapter()
        {
            var adapters = new List<GpuAdapter> { Rtx() };
            adapters[0].Screens = 0;
            DisplayAdapters.AddScreens(adapters, new[]
            {
                new DisplaySource { Adapter = "NVIDIA GeForce RTX 4080 SUPER", HardwareId = @"PCI\VEN_10DE&DEV_2702&SUBSYS_41411458&REV_A1", Attached = true },
                new DisplaySource { Adapter = "NVIDIA GeForce RTX 4080 SUPER", HardwareId = @"PCI\VEN_10DE&DEV_2702&SUBSYS_41411458&REV_A1", Attached = false },
                new DisplaySource { Adapter = "AMD Radeon(TM) Graphics", HardwareId = @"PCI\VEN_1002&DEV_164E&SUBSYS_D0001458&REV_CB", Attached = true },
                new DisplaySource { Adapter = "Microsoft Remote Display Adapter", HardwareId = @"SWD\REMOTEDISPLAYENUM", Attached = true },
                null,
            });
            Assert.AreEqual(2, adapters.Count, "the remote display isn't an adapter in the PC");
            Assert.AreEqual(1, adapters[0].Screens);
            Assert.AreEqual(GpuKind.Integrated, adapters[1].Kind);
            Assert.AreEqual(1, adapters[1].Screens);
            Assert.AreEqual(0x164E, adapters[1].DeviceId);
        }

        [TestMethod]
        public void NvmlReadingsGoOnTheirCard()
        {
            var a = new GpuAdapter { Name = "A", VendorId = GpuKinds.Nvidia, Kind = GpuKind.Card, Bus = 1 };
            var b = new GpuAdapter { Name = "B", VendorId = GpuKinds.Nvidia, Kind = GpuKind.Card, Bus = 5 };
            var list = new List<GpuAdapter> { a, b };
            var s = new NvmlState { Bus = 5, LinkGen = 1, LinkWidth = 8, MaxLinkGen = 4, MaxLinkWidth = 16, Load = 2, PowerLimitW = 250, EnforcedPowerLimitW = 200, DefaultPowerLimitW = 320 };
            GpuQuickChecks.AddNvml(list, s, "B");
            Assert.AreEqual(0, a.NvmlLinkWidth);
            Assert.AreEqual(8, b.NvmlLinkWidth);
            Assert.AreEqual(16, b.NvmlMaxLinkWidth);
            Assert.AreEqual(200, b.PowerLimitW, "the lower of the set limit and the one in force");
            Assert.AreEqual(320, b.DefaultPowerLimitW);

            var none = new List<GpuAdapter>();
            GpuQuickChecks.AddNvml(none, new NvmlState { LinkWidth = 16 }, "NVIDIA GeForce RTX 4080 SUPER");
            Assert.AreEqual(GpuKind.Card, none.Single().Kind, "Windows' list was empty");

            var two = new List<GpuAdapter> { a, b };
            GpuQuickChecks.AddNvml(two, new NvmlState { LinkWidth = 4 }, "?");
            Assert.AreEqual(2, two.Count, "can't tell which card: nothing added");

            int ven, dev;
            PcieLink.HardwareIds(@"PCI\VEN_10DE&DEV_2702&SUBSYS_41411458&REV_A1\4&D0BDF66&0&0009", out ven, out dev);
            Assert.AreEqual(0x10DE, ven);
            Assert.AreEqual(0x2702, dev);
            PcieLink.HardwareIds(null, out ven, out dev);
            Assert.AreEqual(0, ven);
        }

        /// <summary>
        /// Reads this PC and prints what the checks see and find. Not part of the normal run: set ISITCOOKED_READ_PC=1, then
        /// dotnet test tests\IsItCooked.Core.Tests --filter "Name=ReadThisPc" --logger "console;verbosity=detailed"
        /// </summary>
        [TestMethod, TestCategory("Manual")]
        public void ReadThisPc()
        {
            if (Environment.GetEnvironmentVariable("ISITCOOKED_READ_PC") != "1")
                Assert.Inconclusive("Reads this PC: set ISITCOOKED_READ_PC=1 to run it.");
            var x = GpuQuickChecks.Read();
            Console.WriteLine(x);
            var f = GpuQuickChecks.Evaluate(x);
            foreach (var r in f) Console.WriteLine("[" + r.Icon + "] " + r.Title + ": " + r.Detail);
            if (f.Count == 0) Console.WriteLine("No findings.");
            var s = Nvml.State();
            if (s != null)
                Console.WriteLine("NVML: link Gen{0} x{1} of Gen{2} x{3}, limits 0x{4:x} ({5}), load {6}, power limit {7} / in force {8} / default {9} W, bus {10}",
                    s.LinkGen, s.LinkWidth, s.MaxLinkGen, s.MaxLinkWidth, s.Reasons ?? 0, s.Reasons.HasValue ? Nvml.LimitText(s.Reasons.Value) : "?",
                    s.Load, s.PowerLimitW, s.EnforcedPowerLimitW, s.DefaultPowerLimitW, s.Bus);

            // Two seconds of the real sensors through the CSV recorder: the GPU link and limit columns and their numbers.
            var w = new System.IO.StringWriter();
            using (var hw = new HwMonitor())
            using (var csv = new SensorCsv(w))
            {
                csv.Write(hw.Update(), DateTime.Now);
                System.Threading.Thread.Sleep(1000);
                var list = hw.Update();
                csv.Write(list, DateTime.Now);
                foreach (var r in HardwareSnapshot.From(list, null).RowsFor("GPU").Where(r => r.Type == "Info"))
                    Console.WriteLine("GPU tab: " + r.Name + " = " + r.Fmt(r.Value));
            }
            var lines = w.ToString().Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries);
            var head = lines[0].Split(','); var last = lines[lines.Length - 1].Split(',');
            for (int i = 0; i < head.Length; i++)
                if (head[i].Contains("/ PCIe") || head[i].Contains("/ Limited by")) Console.WriteLine("CSV " + head[i] + " = " + last[i]);
        }
    }
}
