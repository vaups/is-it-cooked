// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    /// <summary>Who made the GPU, the CPU and each drive, from the names Windows reports. Picks which official page a finding links to.</summary>
    public static class Vendors
    {
        public const string Nvidia = "NVIDIA", Amd = "AMD", Intel = "Intel";

        const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        /// <summary>Graphics built into AMD processors: "AMD Radeon(TM) Graphics", "AMD Radeon(TM) 780M Graphics", "AMD Radeon(TM) Vega 8 Graphics".</summary>
        static readonly Regex AmdIntegrated = new Regex(@"Radeon(\(TM\))?\s+(\d{3}M\s+|Vega\s+\d+\s+)?Graphics", I);
        /// <summary>Intel's graphics cards (Arc A580, B580); every other Intel GPU is built into the processor.</summary>
        static readonly Regex IntelCard = new Regex(@"Arc(\(TM\))?\s+[AB]\d", I);

        /// <summary>
        /// The maker of the GPU the screen most likely runs on: a graphics card wins over graphics built into the processor.
        /// "NVIDIA", "AMD", "Intel", or null when none is known (a virtual or basic display adapter).
        /// </summary>
        public static string Gpu(IEnumerable<string> names)
        {
            string best = null;
            int bestRank = 0;
            foreach (var name in names ?? new string[0])
            {
                string maker = GpuMaker(name);
                if (maker == null) continue;
                bool card = maker == Nvidia || (maker == Amd && !AmdIntegrated.IsMatch(name)) || (maker == Intel && IntelCard.IsMatch(name));
                int rank = (card ? 10 : 0) + (maker == Nvidia ? 3 : maker == Amd ? 2 : 1);
                if (rank > bestRank) { best = maker; bestRank = rank; }
            }
            return best;
        }

        /// <summary>"NVIDIA GeForce RTX 4080" is NVIDIA, "AMD Radeon RX 7800 XT" AMD, "Intel(R) UHD Graphics 770" Intel; otherwise null.</summary>
        public static string GpuMaker(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Has(name, "NVIDIA")) return Nvidia;
            if (Has(name, "AMD") || Has(name, "Radeon") || Has(name, "ATI ")) return Amd;
            if (Has(name, "Intel")) return Intel;
            return null;
        }

        /// <summary>"AMD" or "Intel" from a processor name such as "AMD Ryzen 7 7800X3D 8-Core Processor"; otherwise null.</summary>
        public static string Cpu(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (Has(name, "AMD") || Has(name, "Ryzen") || Has(name, "Athlon")) return Amd;
            if (Has(name, "Intel")) return Intel;
            return null;
        }

        /// <summary>The GPU maker whose driver a crash dump blames ("nvlddmkm.sys" is NVIDIA's), or null when it isn't a GPU driver.</summary>
        public static string GpuDriverMaker(string module)
        {
            string m = (module ?? "").ToLowerInvariant();
            if (m.StartsWith("nv") && !m.StartsWith("nvme")) return Nvidia;   // nvlddmkm.sys; stornvme and nvme drivers are storage
            if (m.StartsWith("atikmdag") || m.StartsWith("atikmpag") || m.StartsWith("amdkmdag") || m.StartsWith("amdkmpfd")) return Amd;
            if (m.StartsWith("igdkmd")) return Intel;
            return null;
        }

        static readonly KeyValuePair<string, Regex>[] DriveMakers =
        {
            Maker("Samsung", @"Samsung"),
            Maker("WD / SanDisk", @"SanDisk|WD_BLACK\s*SN|WD\s+(Blue|Green|Red)\s|WD\s+PC\s+SN|(^|\s)WDS\d"),
            Maker("Crucial", @"Crucial|^CT\d"),
            Maker("Kingston", @"Kingston"),
            Maker("Seagate", @"Seagate|FireCuda|BarraCuda|IronWolf|^ST\d"),
            Maker("SK hynix", @"hynix|^SH[GP]P\d|^HF[MS]\d"),
            Maker("Solidigm / Intel", @"Solidigm|Intel\s+SSD|(^|\s)SSDP[EF]"),
            Maker("KIOXIA", @"KIOXIA|EXCERIA"),
        };

        static KeyValuePair<string, Regex> Maker(string vendor, string pattern) { return new KeyValuePair<string, Regex>(vendor, new Regex(pattern, I)); }

        /// <summary>
        /// The drive's maker as <see cref="LinkTable"/> names it, from a name such as "Disk 0: CT2000P3PSSD8 (fw P9CR40A)", or
        /// null. Western Digital hard drives ("WDC WD10EZEX") have no maker tool, so only WD and SanDisk SSDs are matched.
        /// </summary>
        public static string DriveMaker(string disk)
        {
            if (string.IsNullOrEmpty(disk)) return null;
            string model = Regex.Replace(disk, @"^\s*Disk\s+\d+:\s*", "", I);
            model = Regex.Replace(model, @"\s*\(fw[^)]*\)\s*$", "", I).Trim();
            foreach (var m in DriveMakers)
                if (m.Value.IsMatch(model)) return m.Key;
            return null;
        }

        static bool Has(string s, string word) { return s.IndexOf(word, System.StringComparison.OrdinalIgnoreCase) >= 0; }
    }
}
