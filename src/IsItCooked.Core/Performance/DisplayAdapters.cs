// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    /// <summary>What kind of graphics adapter this is.</summary>
    public enum GpuKind
    {
        /// <summary>Anything else: a server's onboard chip, a virtual machine's adapter, an unknown vendor.</summary>
        Other,
        /// <summary>The processor's built-in graphics (the motherboard's video outputs).</summary>
        Integrated,
        /// <summary>A graphics card.</summary>
        Card,
    }

    public static class GpuKinds
    {
        public const int Nvidia = 0x10DE, Amd = 0x1002, Intel = 0x8086;

        /// <summary>
        /// Card or built-in graphics, from the PCI vendor and device ID and the name. NVIDIA only makes cards. Intel's cards
        /// have their own device ID ranges (laptop and desktop chips are named "Arc" too). AMD's cards are "Radeon RX / Pro /
        /// VII / R9..."; the built-in ones are "Radeon(TM) Graphics", "Radeon 780M", "Radeon RX Vega 11 Graphics".
        /// </summary>
        public static GpuKind Classify(int vendor, int device, string name)
        {
            name = name ?? "";
            switch (vendor)
            {
                case Nvidia:
                    return GpuKind.Card;
                case Intel:
                    if (device != 0)
                        return (device >= 0x4905 && device <= 0x4909)      // DG1: Iris Xe MAX
                            || (device >= 0x5690 && device <= 0x56FF)       // DG2: Arc A-series
                            || (device >= 0xE200 && device <= 0xE2FF)       // Battlemage: Arc B-series
                            ? GpuKind.Card : GpuKind.Integrated;
                    return Regex.IsMatch(name, @"Arc(\(TM\))?\s+(Pro\s+)?[AB]\d{2,3}|Xe MAX", RegexOptions.IgnoreCase) ? GpuKind.Card : GpuKind.Integrated;
                case Amd:
                    if (Regex.IsMatch(name, @"Vega\s*\d+\s+Graphics", RegexOptions.IgnoreCase)) return GpuKind.Integrated;
                    return Regex.IsMatch(name, @"Radeon\s*(\(TM\))?\s*(RX|Pro|VII|R[579]\s+\d{3}|HD)\b|FirePro|Instinct", RegexOptions.IgnoreCase)
                        ? GpuKind.Card : GpuKind.Integrated;
            }
            return GpuKind.Other;
        }
    }

    /// <summary>One display output of an adapter, as Windows lists them (\\.\DISPLAY1, \\.\DISPLAY2...).</summary>
    public class DisplaySource
    {
        public string Adapter = "";
        /// <summary>"PCI\VEN_10DE&amp;DEV_2702&amp;..." for a PCI adapter; something else for remote, virtual and USB displays.</summary>
        public string HardwareId = "";
        /// <summary>A screen is on and part of the desktop.</summary>
        public bool Attached;
    }

    /// <summary>Which adapter drives each screen, from Windows' display device list (user32 EnumDisplayDevices).</summary>
    public static class DisplayAdapters
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DISPLAY_DEVICE
        {
            public int cb;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
            public int StateFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
        }

        const int AttachedToDesktop = 0x1, MirroringDriver = 0x8;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern bool EnumDisplayDevices(string device, uint index, ref DISPLAY_DEVICE dd, uint flags);

        public static List<DisplaySource> Read()
        {
            var list = new List<DisplaySource>();
            for (uint i = 0; i < 64; i++)
            {
                var dd = new DISPLAY_DEVICE { cb = Marshal.SizeOf(typeof(DISPLAY_DEVICE)) };
                if (!EnumDisplayDevices(null, i, ref dd, 0)) break;
                if ((dd.StateFlags & MirroringDriver) != 0) continue;
                list.Add(new DisplaySource { Adapter = dd.DeviceString ?? "", HardwareId = dd.DeviceID ?? "", Attached = (dd.StateFlags & AttachedToDesktop) != 0 });
            }
            return list;
        }

        /// <summary>
        /// Counts each adapter's screens. A PCI adapter that only this list knows (the device list couldn't be read) is
        /// added; remote, virtual and USB displays are left out.
        /// </summary>
        public static void AddScreens(List<GpuAdapter> adapters, IEnumerable<DisplaySource> sources)
        {
            foreach (var s in sources ?? new DisplaySource[0])
            {
                if (s == null || !s.HardwareId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) continue;
                int vendor, device;
                PcieLink.HardwareIds(s.HardwareId, out vendor, out device);
                var a = adapters.FirstOrDefault(x => x.VendorId == vendor && x.DeviceId == device);
                if (a == null)
                {
                    a = new GpuAdapter { Name = s.Adapter, VendorId = vendor, DeviceId = device, Kind = GpuKinds.Classify(vendor, device, s.Adapter) };
                    adapters.Add(a);
                }
                if (s.Attached) a.Screens++;
            }
        }
    }
}
