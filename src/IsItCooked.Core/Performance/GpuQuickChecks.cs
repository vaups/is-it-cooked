// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace IsItCooked
{
    /// <summary>One graphics adapter as the GPU quick checks see it. 0 means "not known".</summary>
    public class GpuAdapter
    {
        public string Name = "";
        /// <summary>PCI vendor and device ID: 0x10DE NVIDIA, 0x1002 AMD, 0x8086 Intel.</summary>
        public int VendorId, DeviceId;
        public GpuKind Kind;
        /// <summary>Screens on the desktop that this adapter drives.</summary>
        public int Screens;
        /// <summary>PCI bus number, -1 when unknown.</summary>
        public int Bus = -1;

        /// <summary>PCIe link from Windows' device properties, read when the card started. Speed 4 = Gen4.</summary>
        public int LinkGen, LinkWidth, MaxLinkGen, MaxLinkWidth;
        /// <summary>The most lanes the slot (the port above the card) can give, when Windows reports it.</summary>
        public int SlotMaxWidth;

        /// <summary>NVIDIA only, from NVML: the live link, and the most this card can use in this slot.</summary>
        public int NvmlLinkGen, NvmlLinkWidth, NvmlMaxLinkGen, NvmlMaxLinkWidth;
        /// <summary>NVIDIA only: GPU load in %.</summary>
        public double? Load;
        /// <summary>NVIDIA only: the power limit in force and the card's default, in W.</summary>
        public double PowerLimitW, DefaultPowerLimitW;

        public bool IsCard { get { return Kind == GpuKind.Card; } }
    }

    /// <summary>Everything the GPU quick checks look at. <see cref="GpuQuickChecks.Read"/> fills it from this PC; tests build it by hand.</summary>
    public class GpuQuickInputs
    {
        public bool IsLaptop;
        public bool OnBattery;
        public List<GpuAdapter> Adapters = new List<GpuAdapter>();

        /// <summary>The raw readings, one adapter per line, for the CLI and manual tests.</summary>
        public override string ToString()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Laptop: " + IsLaptop + "   On battery: " + OnBattery);
            foreach (var a in Adapters)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0} [{1:X4}:{2:X4}] {3}, bus {4}, screens {5} |Windows: Gen{6} x{7} of Gen{8} x{9}, slot max x{10} | NVML: Gen{11} x{12} of Gen{13} x{14}, load {15}, power limit {16:0.#} of {17:0.#} W",
                    a.Name, a.VendorId, a.DeviceId, a.Kind, a.Bus, a.Screens, a.LinkGen, a.LinkWidth, a.MaxLinkGen, a.MaxLinkWidth, a.SlotMaxWidth,
                    a.NvmlLinkGen, a.NvmlLinkWidth, a.NvmlMaxLinkGen, a.NvmlMaxLinkWidth, a.Load.HasValue ? a.Load.Value + "%" : "?", a.PowerLimitW, a.DefaultPowerLimitW));
            return sb.ToString();
        }
    }

    /// <summary>
    /// Quick GPU checks that run with every scan and record nothing: a screen plugged into the motherboard, a card in a slow
    /// slot, a laptop on battery and a lowered power limit. Evaluate decides (no I/O); Read gathers the inputs.
    /// Titles are the short fact; Detail says what it means and Steps what to do. The app shows both on click.
    /// </summary>
    public static class GpuQuickChecks
    {
        /// <summary>Above this GPU load the card isn't idle, so the slot check waits.</summary>
        public const double IdleLoadPercent = 20;
        /// <summary>A card running as wide as a slot of this many lanes or more isn't worth moving.</summary>
        public const int FullSlotWidth = 8;
        /// <summary>A power limit below this share of the default counts as turned down.</summary>
        public const int PowerLimitPercent = 95;

        public static List<Finding> Evaluate(GpuQuickInputs x)
        {
            var f = new List<Finding>();
            if (x == null) return f;
            var adapters = (x.Adapters ?? new List<GpuAdapter>()).Where(a => a != null).ToList();
            var cards = adapters.Where(a => a.IsCard).ToList();
            if (cards.Count == 0) return f;   // every check is about a graphics card

            // a. Every screen on the processor's graphics. Laptops are built that way.
            int onBoard = ScreensOnMotherboard(x);
            if (onBoard > 0)
                f.Add(Found(2, onBoard == 1 ? "Screen on motherboard" : onBoard + " screens on motherboard",
                    "Games then run on the processor's built-in graphics.",
                    "Plug " + (onBoard == 1 ? "it" : "them") + " into the graphics card instead."));

            // b. Fewer PCIe lanes than the card can use. AMD cards drop lanes when idle, and laptops wire fewer on purpose.
            if (!x.IsLaptop)
                foreach (var c in cards)
                {
                    if (c.VendorId == GpuKinds.Amd || (c.Load.HasValue && c.Load.Value > IdleLoadPercent)) continue;
                    int now = Smallest(c.LinkWidth, c.NvmlLinkWidth);
                    int max = c.MaxLinkWidth > 0 ? c.MaxLinkWidth : c.NvmlMaxLinkWidth;
                    int slot = SlotWidth(c);
                    if (now <= 0 || max <= 0 || now >= max) continue;
                    if (now == slot && slot >= FullSlotWidth) continue;   // an x8 top slot: nowhere better to go, and it costs little
                    string title = "GPU at x" + now + " (can do x" + max + ")";
                    f.Add(now == slot
                        ? Found(2, title, "It's in a slot with only " + now + " of its " + max + " data lanes.", "Move it to the top long slot.")
                        : Found(2, title, "It uses " + now + " of its " + max + " data lanes to the motherboard.",
                            "Put it in the top long slot.", "Push it all the way in.", "If it's on a riser cable, try without it."));
                }

            // c. On battery with a graphics card. A warning, not a tip: it's the first thing to fix when games run slowly.
            if (x.OnBattery)
                f.Add(Found(2, "On battery", "Graphics cards run much slower without the charger.", "Plug in the charger."));

            // d. NVIDIA power limit below the default. Laptops change it themselves, and on battery (c) says why.
            if (!x.IsLaptop && !x.OnBattery)
                foreach (var c in cards.Where(a => a.VendorId == GpuKinds.Nvidia && a.PowerLimitW > 0 && a.DefaultPowerLimitW > 0))
                {
                    int pct = (int)Math.Round(c.PowerLimitW * 100 / c.DefaultPowerLimitW);
                    if (pct >= PowerLimitPercent) continue;
                    f.Add(Found(2, "Power limit " + pct + "%",
                        string.Format(CultureInfo.InvariantCulture, "{0:0} W instead of the normal {1:0} W, so the card runs slower.", c.PowerLimitW, c.DefaultPowerLimitW),
                        "Set the power limit back to 100% in your tuning app, such as MSI Afterburner."));
                }
            return f.OrderByDescending(r => r.Level).ToList();
        }

        /// <summary>
        /// Screens on the processor's built-in graphics while a graphics card drives none; 0 on laptops (built that way) and
        /// without a card. FindingRules uses it too: the "turn integrated graphics off" tip would black out those screens.
        /// </summary>
        public static int ScreensOnMotherboard(GpuQuickInputs x)
        {
            if (x == null || x.IsLaptop) return 0;
            var adapters = (x.Adapters ?? new List<GpuAdapter>()).Where(a => a != null).ToList();
            var cards = adapters.Where(a => a.IsCard).ToList();
            if (cards.Count == 0 || cards.Sum(a => a.Screens) > 0) return 0;
            return adapters.Where(a => a.Kind == GpuKind.Integrated).Sum(a => a.Screens);
        }

        static Finding Found(int level, string title, string detail, params string[] steps)
        {
            var f = new Finding(level, "GPU", title, detail);
            f.Steps.AddRange(steps);
            return f;
        }

        /// <summary>
        /// The most lanes the card's slot gives, or 0 when unknown. Windows rarely reports it on the port above the card, so
        /// NVML's maximum stands in when it is below the card's own: NVML reports the smaller of the card and the slot.
        /// </summary>
        static int SlotWidth(GpuAdapter c)
        {
            if (c.SlotMaxWidth > 0) return c.SlotMaxWidth;
            return c.NvmlMaxLinkWidth > 0 && c.NvmlMaxLinkWidth < c.MaxLinkWidth ? c.NvmlMaxLinkWidth : 0;
        }

        /// <summary>The smallest of the known (non-zero) values, or 0.</summary>
        static int Smallest(params int[] v)
        {
            var known = v.Where(n => n > 0).ToList();
            return known.Count == 0 ? 0 : known.Min();
        }

        /// <summary>Reads the inputs from this PC. Never throws: what can't be read stays empty or false.</summary>
        public static GpuQuickInputs Read()
        {
            var x = new GpuQuickInputs();
            try { x.IsLaptop = PowerSource.IsLaptop(); } catch { }
            try { x.OnBattery = PowerSource.OnBattery(); } catch { }
            try { x.Adapters = PcieLink.ReadAdapters(); } catch { x.Adapters = new List<GpuAdapter>(); }
            try { DisplayAdapters.AddScreens(x.Adapters, DisplayAdapters.Read()); } catch { }
            try { AddNvml(x.Adapters, Nvml.State(), Nvml.Name); } catch { }
            return x;
        }

        /// <summary>Puts NVML's readings on the NVIDIA card they belong to (same PCI bus), adding the card if Windows didn't list it.</summary>
        internal static void AddNvml(List<GpuAdapter> adapters, NvmlState s, string name)
        {
            if (s == null) return;
            var nv = adapters.Where(a => a.VendorId == GpuKinds.Nvidia).ToList();
            var c = nv.FirstOrDefault(a => s.Bus >= 0 && a.Bus == s.Bus) ?? (nv.Count == 1 ? nv[0] : null);
            if (c == null)
            {
                if (nv.Count > 0) return;   // several cards and no way to tell which one NVML read
                c = new GpuAdapter { Name = name ?? "NVIDIA", VendorId = GpuKinds.Nvidia, Kind = GpuKind.Card, Bus = s.Bus };
                adapters.Add(c);
            }
            c.NvmlLinkGen = s.LinkGen; c.NvmlLinkWidth = s.LinkWidth;
            c.NvmlMaxLinkGen = s.MaxLinkGen; c.NvmlMaxLinkWidth = s.MaxLinkWidth;
            c.Load = s.Load;
            c.PowerLimitW = Smallest((int)Math.Round(s.EnforcedPowerLimitW * 1000), (int)Math.Round(s.PowerLimitW * 1000)) / 1000.0;
            c.DefaultPowerLimitW = s.DefaultPowerLimitW;
        }
    }
}
