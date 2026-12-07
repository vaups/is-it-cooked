// SPDX-License-Identifier: GPL-3.0-or-later
using System.Text.RegularExpressions;

namespace IsItCooked
{
    /// <summary>Whether the RAM runs at its stock speed: then EXPO/XMP is off, and telling people to turn it off changes nothing.</summary>
    public static class RamSpeed
    {
        /// <summary>SMBIOS memory types, as Win32_PhysicalMemory.SMBIOSMemoryType gives them.</summary>
        public const int Ddr4 = 26, Ddr5 = 34;

        /// <summary>
        /// True when <paramref name="configured"/> MT/s is a stock speed: below the speed in the part number ("F5-5200J4040A24G"
        /// is a 5200 kit), or at most the base speed of DDR4 (2133) or DDR5 (4800). Faster than the module's own rated speed
        /// (<paramref name="rated"/>) is EXPO/XMP. When it can't tell, false: the EXPO/XMP advice stays.
        /// </summary>
        public static bool AtStock(int configured, int rated, string partNumber, int memoryType)
        {
            if (configured <= 0) return false;
            if (rated > 0 && configured > rated) return false;
            int kit = PartSpeed(partNumber);
            if (kit > 0) return configured < kit;
            return (memoryType == Ddr5 && configured <= 4800) || (memoryType == Ddr4 && configured <= 2133);
        }

        /// <summary>The speed in a part number, as G.Skill, Corsair and others write it ("F5-6000J3038F16G", "CMK32GX5M2B5600C36"), or 0.</summary>
        internal static int PartSpeed(string partNumber)
        {
            foreach (Match m in Regex.Matches(partNumber ?? "", @"(?<!\d)\d{4}(?!\d)"))
            {
                int v = int.Parse(m.Value);
                if (v >= 1600 && v <= 12000) return v;
            }
            return 0;
        }
    }
}
