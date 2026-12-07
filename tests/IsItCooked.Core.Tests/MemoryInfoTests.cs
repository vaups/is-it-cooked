// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>What the app reads about the memory sticks: whether they run at stock speed, and their names.</summary>
    [TestClass]
    public class MemoryInfoTests
    {
        [TestMethod]
        [DataRow(4800, 4800, "F5-5200J4040A24G", RamSpeed.Ddr5, true, "a 5200 kit at DDR5's base speed")]
        [DataRow(5200, 5200, "F5-5200J4040A24G", RamSpeed.Ddr5, false, "EXPO on")]
        [DataRow(6000, 4800, "", RamSpeed.Ddr5, false, "faster than the stick's own rating")]
        [DataRow(4800, 4800, "M425R2GA3BB0-CQKOL", RamSpeed.Ddr5, true, "no speed in the part number: DDR5 base")]
        [DataRow(5600, 5600, "M425R2GA3BB0-CWMOL", RamSpeed.Ddr5, false, "can't tell: the EXPO/XMP advice stays")]
        [DataRow(2133, 2133, "", RamSpeed.Ddr4, true, "DDR4 base")]
        [DataRow(3600, 3600, "CMK16GX4M2B3600C18", RamSpeed.Ddr4, false, "XMP on")]
        [DataRow(0, 0, "F5-6000J3038F16G", RamSpeed.Ddr5, false, "unknown speed")]
        public void RamAtStockSpeed(int configured, int rated, string part, int type, bool stock, string why)
        {
            Assert.AreEqual(stock, RamSpeed.AtStock(configured, rated, part, type), why);
        }

        [TestMethod]
        public void TheKitSpeedComesFromThePartNumber()
        {
            Assert.AreEqual(5200, RamSpeed.PartSpeed("F5-5200J4040A24G"), "the first speed, not the timings");
            Assert.AreEqual(5600, RamSpeed.PartSpeed("CMK32GX5M2B5600C36"));
            Assert.AreEqual(0, RamSpeed.PartSpeed("KF432C16BB/16"), "Kingston writes 3200 as 32");
            Assert.AreEqual(0, RamSpeed.PartSpeed("HMCG88AGBUA081N"));
            Assert.AreEqual(0, RamSpeed.PartSpeed(null));
        }

        [TestMethod]
        public void GarbledModuleNamesAreCutAtTheJunk()
        {
            Assert.AreEqual("G Skill Intl - F5-5200J (#3)", HwMonitor.CleanName("G Skill Intl - F5-5200J   ??z    ?>?>?> }? (#3)"));
            Assert.AreEqual("Kingston (#0)", HwMonitor.CleanName("Kingston\u0001\u0002 (#0)"));
            Assert.AreEqual("Corsair", HwMonitor.CleanName("Corsair ��"));
            Assert.AreEqual("G Skill Intl - F5-5200J4040A24G (#1)", HwMonitor.CleanName("G Skill Intl - F5-5200J4040A24G (#1)"));
            Assert.AreEqual("NVIDIA GeForce RTX 4070", HwMonitor.CleanName("NVIDIA GeForce RTX 4070"));
            Assert.AreEqual("??? (#2)", HwMonitor.CleanName("??? (#2)"), "nothing left: the name stays as it was");
            Assert.IsNull(HwMonitor.CleanName(null));
        }
    }
}
