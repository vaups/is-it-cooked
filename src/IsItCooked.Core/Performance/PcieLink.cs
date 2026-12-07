// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace IsItCooked
{
    /// <summary>
    /// The graphics adapters Windows knows (Device Manager's "Display adapters" that sit on the PCI bus) and their PCIe link,
    /// from the device properties Windows keeps for each PCI device. Works for any vendor and needs no admin rights.
    /// Windows reads the link when the device starts, so the speed is the one at boot, not the live one.
    /// </summary>
    public static class PcieLink
    {
        const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";
        const uint CM_GETIDLIST_FILTER_PRESENT = 0x100, CM_GETIDLIST_FILTER_CLASS = 0x200;
        const uint DEVPROP_TYPE_UINT32 = 0x7, DEVPROP_TYPE_STRING = 0x12;

        [StructLayout(LayoutKind.Sequential)]
        struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
            public DEVPROPKEY(string guid, uint pid) { fmtid = new Guid(guid); this.pid = pid; }
        }

        // DEVPKEY_PciDevice_* (pciprop.h): speed 1 = 2.5 GT/s (Gen1) ... 4 = 16 GT/s (Gen4), 5 = Gen5; width = lanes.
        const string PciDevice = "3ab22e31-8264-4b4e-9af5-a8d2d8e33e62";
        static readonly DEVPROPKEY CurrentLinkSpeed = new DEVPROPKEY(PciDevice, 9), CurrentLinkWidth = new DEVPROPKEY(PciDevice, 10),
                                   MaxLinkSpeed = new DEVPROPKEY(PciDevice, 11), MaxLinkWidth = new DEVPROPKEY(PciDevice, 12);
        const string Device = "a45c254e-df1c-4efd-8020-67d146a850e0";
        static readonly DEVPROPKEY DeviceDesc = new DEVPROPKEY(Device, 2), FriendlyName = new DEVPROPKEY(Device, 14), BusNumber = new DEVPROPKEY(Device, 23);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_Size(out uint len, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List(string filter, IntPtr buffer, uint len, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNode(out uint devInst, string id, uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent, uint devInst, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        static extern int CM_Get_DevNode_Property(uint devInst, ref DEVPROPKEY key, out uint type, byte[] buffer, ref uint size, uint flags);

        /// <summary>Every present PCI graphics adapter with its link. Empty when Windows can't be asked.</summary>
        public static List<GpuAdapter> ReadAdapters()
        {
            var list = new List<GpuAdapter>();
            foreach (var id in DisplayDeviceIds())
            {
                if (!id.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase)) continue;   // not a card: remote, virtual or USB displays
                uint dev;
                if (CM_Locate_DevNode(out dev, id, 0) != 0) continue;
                int vendor, device;
                HardwareIds(id, out vendor, out device);
                var a = new GpuAdapter
                {
                    Name = Text(dev, FriendlyName) ?? Text(dev, DeviceDesc) ?? id,
                    VendorId = vendor, DeviceId = device,
                    Bus = (int?)Number(dev, BusNumber) ?? -1,
                    LinkGen = (int)(Number(dev, CurrentLinkSpeed) ?? 0), LinkWidth = (int)(Number(dev, CurrentLinkWidth) ?? 0),
                    MaxLinkGen = (int)(Number(dev, MaxLinkSpeed) ?? 0), MaxLinkWidth = (int)(Number(dev, MaxLinkWidth) ?? 0),
                };
                a.Kind = GpuKinds.Classify(vendor, device, a.Name);
                // The port above the card is the slot. Windows often doesn't report its link (bridges rarely get these
                // properties), so this stays 0 on many PCs; NVML's maximum covers NVIDIA cards there.
                uint parent;
                if (CM_Get_Parent(out parent, dev, 0) == 0) a.SlotMaxWidth = (int)(Number(parent, MaxLinkWidth) ?? 0);
                list.Add(a);
            }
            return list;
        }

        /// <summary>"PCI\VEN_10DE&amp;DEV_2702&amp;SUBSYS_..." to 0x10DE and 0x2702 (0 when missing).</summary>
        public static void HardwareIds(string id, out int vendor, out int device)
        {
            vendor = Hex(id, "VEN_");
            device = Hex(id, "DEV_");
        }

        static int Hex(string id, string tag)
        {
            if (id == null) return 0;
            int i = id.IndexOf(tag, StringComparison.OrdinalIgnoreCase), v;
            if (i < 0 || i + tag.Length + 4 > id.Length) return 0;
            return int.TryParse(id.Substring(i + tag.Length, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v) ? v : 0;
        }

        static List<string> DisplayDeviceIds()
        {
            var ids = new List<string>();
            uint flags = CM_GETIDLIST_FILTER_CLASS | CM_GETIDLIST_FILTER_PRESENT, len;
            if (CM_Get_Device_ID_List_Size(out len, DisplayClass, flags) != 0 || len == 0) return ids;
            IntPtr buf = Marshal.AllocHGlobal((int)len * 2);
            try
            {
                if (CM_Get_Device_ID_List(DisplayClass, buf, len, flags) != 0) return ids;
                // A list of strings, each ending in a zero, with one more zero at the end.
                foreach (var s in Marshal.PtrToStringUni(buf, (int)len).Split('\0'))
                    if (s.Length > 0) ids.Add(s);
            }
            finally { Marshal.FreeHGlobal(buf); }
            return ids;
        }

        static byte[] Property(uint dev, DEVPROPKEY key, uint wantType)
        {
            uint type, size = 0;
            CM_Get_DevNode_Property(dev, ref key, out type, null, ref size, 0);   // asks for the size
            if (size == 0 || size > 4096) return null;
            var buf = new byte[size];
            if (CM_Get_DevNode_Property(dev, ref key, out type, buf, ref size, 0) != 0 || type != wantType) return null;
            return buf;
        }

        static uint? Number(uint dev, DEVPROPKEY key)
        {
            var b = Property(dev, key, DEVPROP_TYPE_UINT32);
            return b != null && b.Length >= 4 ? BitConverter.ToUInt32(b, 0) : (uint?)null;
        }

        static string Text(uint dev, DEVPROPKEY key)
        {
            var b = Property(dev, key, DEVPROP_TYPE_STRING);
            if (b == null) return null;
            string s = Encoding.Unicode.GetString(b).TrimEnd('\0').Trim();
            return s.Length > 0 ? s : null;
        }
    }
}
