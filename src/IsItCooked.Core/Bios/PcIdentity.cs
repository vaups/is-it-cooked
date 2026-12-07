// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace IsItCooked
{
    /// <summary>A driver as Windows has it: the device, its maker, the version and the driver's own date.</summary>
    public sealed class DriverInfo
    {
        /// <summary>"NVIDIA GeForce RTX 4080 SUPER", "AMD SMBUS", "AMD Chipset Software".</summary>
        public string Device = "";
        /// <summary>"NVIDIA", "AMD", "Intel", or "" when unknown.</summary>
        public string Vendor = "";
        /// <summary>The version Windows shows, such as 32.0.16.2147.</summary>
        public string Version = "";
        public DateTime? Date;

        /// <summary>The version people know: 621.47 for NVIDIA's 32.0.16.2147, others as Windows shows them.</summary>
        public string FriendlyVersion { get { return GpuDrivers.FriendlyVersion(Vendor, Version); } }
    }

    /// <summary>One row of Win32_PnPSignedDriver, as the chipset driver is picked from them.</summary>
    public sealed class SignedDriver
    {
        public string Device = "";
        public string Version = "";
        public DateTime? Date;
        public string Provider = "";
        public string HardwareId = "";
    }

    /// <summary>One program in Windows' installed apps list (the Uninstall registry keys).</summary>
    public sealed class InstalledApp
    {
        public string Name = "";
        public string Version = "";
    }

    /// <summary>
    /// What this PC is: the motherboard (or, for laptops and prebuilts, the maker's model), the BIOS, the GPU drivers and
    /// the chipset driver. <see cref="Read"/> fills the fields from WMI; everything else here is worked out from them, so
    /// tests build one by hand. The serial number is never read here: see <see cref="ServiceTag"/>.
    /// </summary>
    public sealed class PcIdentity
    {
        // ---- as Windows reports them (placeholders such as "Default string" already removed) ----
        public string BoardMaker = "", BoardProduct = "", BoardVersion = "";
        public string SystemMaker = "", SystemModel = "", SystemFamily = "";
        /// <summary>Win32_ComputerSystemProduct.Version: Lenovo puts the name people know here ("ThinkPad X1 Carbon Gen 11").</summary>
        public string ProductVersion = "";
        /// <summary>Win32_SystemEnclosure.ChassisTypes: 3 desktop, 9 laptop, 10 notebook and so on.</summary>
        public int[] ChassisTypes = new int[0];
        /// <summary>Win32_ComputerSystem.PCSystemType: 1 desktop, 2 mobile.</summary>
        public int PcSystemType;
        /// <summary>"AuthenticAMD" or "GenuineIntel".</summary>
        public string CpuMaker = "";
        public string BiosVersion = "";
        public DateTime? BiosDate;
        /// <summary>Graphics cards on the PCI bus, discrete first.</summary>
        public List<DriverInfo> Gpus = new List<DriverInfo>();
        /// <summary>The AMD or Intel chipset driver, numbered as its package when that is installed, or null when none was found.</summary>
        public DriverInfo Chipset;

        // ---- worked out ----

        /// <summary>A laptop, tablet or convertible, by its chassis.</summary>
        public bool IsLaptop { get { return IsLaptopChassis(ChassisTypes, PcSystemType); } }

        /// <summary>Hyper-V, VMware, VirtualBox, QEMU: there's no BIOS to update.</summary>
        public bool IsVirtual { get { return IsVirtualMachine(SystemMaker, SystemModel); } }

        /// <summary>
        /// A laptop or a prebuilt from a PC maker: its BIOS comes from the maker's page for the model, not from a
        /// motherboard page. A self-built desktop (or one from a shop that used a retail board) is not.
        /// </summary>
        public bool IsOem
        {
            get
            {
                if (IsLaptop || OemMakers.IsMatch(SystemMaker)) return true;
                return BoardProduct.Length == 0 && SystemModel.Length > 0;
            }
        }

        /// <summary>The vendor whose support site has this PC's BIOS ("ASUS", "Dell"...), or null.</summary>
        public string Vendor
        {
            get
            {
                if (IsVirtual) return null;
                return IsOem ? BoardSupport.VendorOf(SystemMaker) ?? BoardSupport.VendorOf(BoardMaker)
                             : BoardSupport.VendorOf(BoardMaker) ?? BoardSupport.VendorOf(SystemMaker);
            }
        }

        /// <summary>"AMD" or "Intel", from the CPU (ASRock's pages are filed under it), or null.</summary>
        public string Platform
        {
            get
            {
                if (CpuMaker.IndexOf("AMD", StringComparison.OrdinalIgnoreCase) >= 0) return "AMD";
                if (CpuMaker.IndexOf("Intel", StringComparison.OrdinalIgnoreCase) >= 0) return "Intel";
                return Chipset != null && (Chipset.Vendor == "AMD" || Chipset.Vendor == "Intel") ? Chipset.Vendor : null;
            }
        }

        /// <summary>The model's own name, without the maker: "X870 AORUS ELITE WIFI7 ICE", "ThinkPad X1 Carbon Gen 11", "XPS 15 9530".</summary>
        public string ModelName
        {
            get
            {
                if (!IsOem && BoardProduct.Length > 0) return BoardSupport.WithoutMsiCode(BoardProduct);
                string model = SystemModel;
                // Lenovo's Model is a machine type such as 21HMCTO1WW; the name people know is elsewhere.
                if (BoardSupport.VendorOf(SystemMaker) == "Lenovo")
                    model = FirstOf(ProductVersion, SystemFamily, SystemModel);
                // ASUS laptops repeat the model code: "ROG Zephyrus G14 GA402RJ_GA402RJ".
                int u = model.LastIndexOf('_');
                if (u > 0 && model.Substring(0, u).Split(' ').Last().Equals(model.Substring(u + 1), StringComparison.OrdinalIgnoreCase))
                    model = model.Substring(0, u);
                return model.Length > 0 ? model : BoardProduct;
            }
        }

        /// <summary>"Gigabyte X870 AORUS ELITE WIFI7 ICE", "Lenovo ThinkPad X1 Carbon Gen 11", "HP Pavilion Laptop 15-eg0xxx".</summary>
        public string Name
        {
            get
            {
                string model = ModelName;
                string maker = Vendor ?? ShortMaker(IsOem ? FirstOf(SystemMaker, BoardMaker) : FirstOf(BoardMaker, SystemMaker));
                if (model.Length == 0) return maker;
                if (maker.Length == 0 || model.StartsWith(maker + " ", StringComparison.OrdinalIgnoreCase)) return model;
                return maker + " " + model;
            }
        }

        // ---- pure helpers, for the reads below and for tests ----

        /// <summary>PC makers whose desktops are prebuilts: their BIOS comes per model, not per board.</summary>
        static readonly Regex OemMakers = new Regex(
            @"\b(Dell|Alienware|HP|Hewlett|Lenovo|Acer|Microsoft|Apple|Fujitsu|Toshiba|Dynabook|Samsung|Medion|Razer|Framework|Panasonic|Huawei|Xiaomi|LG Electronics)\b",
            RegexOptions.IgnoreCase);

        /// <summary>Text BIOS makers leave in fields they don't fill.</summary>
        static readonly string[] Placeholders =
        {
            "default string", "to be filled by o.e.m.", "to be filled by oem", "system product name", "system manufacturer",
            "system version", "system serial number", "base board product name", "base board version", "not applicable",
            "not specified", "not available", "none", "n/a", "x.x", "invalid", "undefined", "type1productconfigid",
            "0123456789", "123456789", "chassis manufacture", "oem", "o.e.m.",
        };

        /// <summary>True for "Default string", "To be filled by O.E.M.", "x.x" and the like.</summary>
        public static bool IsPlaceholder(string s)
        {
            string v = (s ?? "").Trim().ToLowerInvariant();
            return v.Length == 0 || Placeholders.Contains(v) || v.Trim('0', '.', ' ').Length == 0;
        }

        static readonly Regex Spaces = new Regex(@"\s+");

        /// <summary>Trimmed, with single spaces; "" for a placeholder.</summary>
        public static string Clean(string s)
        {
            string v = Spaces.Replace((s ?? "").Trim(), " ");
            return IsPlaceholder(v) ? "" : v;
        }

        /// <summary>The date in a WMI time such as "20261128000000.000000-000". Windows writes driver and BIOS dates as UTC
        /// midnight, so the date part is the date; converting to local time would move it a day back west of Greenwich.</summary>
        public static DateTime? ParseWmiDate(string dmtf)
        {
            string v = (dmtf ?? "").Trim();
            DateTime d;
            if (v.Length >= 8 && DateTime.TryParseExact(v.Substring(0, 8), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d.Year >= 1980)
                return d;
            return null;
        }

        /// <summary>Portable 8, Laptop 9, Notebook 10, Hand Held 11, Sub Notebook 14, Tablet 30, Convertible 31, Detachable 32.</summary>
        static readonly int[] LaptopChassis = { 8, 9, 10, 11, 14, 30, 31, 32 };

        public static bool IsLaptopChassis(IEnumerable<int> chassisTypes, int pcSystemType)
        {
            return pcSystemType == 2 || (chassisTypes ?? Enumerable.Empty<int>()).Any(t => LaptopChassis.Contains(t));
        }

        public static bool IsVirtualMachine(string maker, string model)
        {
            string m = (maker ?? "") + " " + (model ?? "");
            return Regex.IsMatch(m, @"Virtual Machine|VMware|VirtualBox|innotek|QEMU|\bKVM\b|\bXen\b|Parallels|Standard PC \(", RegexOptions.IgnoreCase);
        }

        /// <summary>"AMD", "Intel" or "" for a PCI hardware id.</summary>
        public static string PciVendor(string hardwareId)
        {
            string id = (hardwareId ?? "").ToUpperInvariant();
            if (id.StartsWith(@"PCI\VEN_1022", StringComparison.Ordinal)) return "AMD";
            if (id.StartsWith(@"PCI\VEN_8086", StringComparison.Ordinal)) return "Intel";
            return "";
        }

        /// <summary>
        /// The chipset driver from the system devices' drivers: AMD's or Intel's own driver for a chipset device on the PCI
        /// bus (Windows' built-in drivers don't count). The SMBus driver comes with every chipset package, so it is the
        /// one to pick; then the PCI bridges, then the newest. Null when the chipset runs on Windows' own drivers.
        /// Its version is that one driver's: <see cref="WithPackage"/> puts the package's in its place.
        /// </summary>
        public static DriverInfo PickChipset(IEnumerable<SignedDriver> drivers)
        {
            var own = (drivers ?? Enumerable.Empty<SignedDriver>())
                .Where(d => d != null && PciVendor(d.HardwareId).Length > 0 && !string.IsNullOrWhiteSpace(d.Version) &&
                            (d.Provider ?? "").IndexOf("Microsoft", StringComparison.OrdinalIgnoreCase) < 0)
                .ToList();
            var best = own.OrderBy(d => (d.Device ?? "").IndexOf("SMBus", StringComparison.OrdinalIgnoreCase) >= 0 ? 0
                                       : (d.Device ?? "").IndexOf("PCI", StringComparison.OrdinalIgnoreCase) >= 0 ? 1 : 2)
                          .ThenByDescending(d => d.Date ?? DateTime.MinValue)
                          .FirstOrDefault();
            if (best == null) return null;
            return new DriverInfo { Device = Clean(best.Device), Vendor = PciVendor(best.HardwareId), Version = best.Version.Trim(), Date = best.Date };
        }

        /// <summary>The chipset packages' names in the installed apps list ("AMD_Chipset_Drivers" is AMD's too).</summary>
        static readonly Regex AmdPackage = new Regex(@"^AMD[ _]Chipset[ _](Software|Drivers)$", RegexOptions.IgnoreCase),
                              IntelPackage = new Regex(@"^Intel\b.*\bChipset Device Software$", RegexOptions.IgnoreCase);

        /// <summary>
        /// The chipset driver numbered as AMD's, Intel's and the board makers' download pages number it: the version of
        /// the AMD Chipset Software or Intel Chipset Device Software package, not of the one driver
        /// <see cref="PickChipset"/> found in it (package 7.12.04.858 brings AMD's SMBus driver 2.0.0.25). The date
        /// stays the driver's: the installed apps list has none. Without the chipset maker's own package (Windows Update
        /// installed the drivers, or it's a leftover from another CPU maker's chipset) the driver stays as it is.
        /// </summary>
        public static DriverInfo WithPackage(DriverInfo chipset, IEnumerable<InstalledApp> apps)
        {
            if (chipset == null) return null;
            var name = chipset.Vendor == "AMD" ? AmdPackage : chipset.Vendor == "Intel" ? IntelPackage : null;
            if (name == null) return chipset;
            var package = (apps ?? Enumerable.Empty<InstalledApp>())
                .Where(a => a != null && !string.IsNullOrWhiteSpace(a.Version) && name.IsMatch(Clean(a.Name)))
                .OrderByDescending(a => VersionOf(a.Version))
                .FirstOrDefault();
            if (package == null) return chipset;
            return new DriverInfo
            {
                Device = chipset.Vendor == "AMD" ? "AMD Chipset Software" : "Intel Chipset Device Software",
                Vendor = chipset.Vendor, Version = package.Version.Trim(), Date = chipset.Date,
            };
        }

        static Version VersionOf(string s)
        {
            Version v;
            return Version.TryParse((s ?? "").Trim(), out v) ? v : new Version(0, 0);
        }

        /// <summary>A graphics card from Win32_VideoController, or null for remote-desktop and other non-PCI adapters.</summary>
        public static DriverInfo GpuFrom(string name, string version, string date, string pnpId)
        {
            if (!(pnpId ?? "").StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) || GpuDrivers.Key(pnpId) == null) return null;
            string vendor = GpuDrivers.Vendor(pnpId);
            return new DriverInfo { Device = Clean(name), Vendor = vendor == "GPU" ? "" : vendor, Version = (version ?? "").Trim(), Date = ParseWmiDate(date) };
        }

        /// <summary>"Gigabyte" for "Gigabyte Technology Co., Ltd.", for makers the support table doesn't know.</summary>
        public static string ShortMaker(string maker)
        {
            string m = Clean(maker);
            m = Regex.Replace(m, @"[,.]?\s*(Co\.,?\s*Ltd\.?|Ltd\.?|Inc\.?|Corporation|Corp\.?|GmbH|LLC|Limited|International|Technology|Computer)\b\.?", "", RegexOptions.IgnoreCase).Trim(' ', ',', '.');
            return m;
        }

        static string FirstOf(params string[] values) { return values.FirstOrDefault(v => !string.IsNullOrEmpty(v)) ?? ""; }

        // ---- reading this PC ----

        /// <summary>Reads this PC from WMI. Slow (a second or two for the chipset driver): call it off the UI thread.
        /// Anything Windows can't answer stays empty; nothing here throws.</summary>
        public static PcIdentity Read()
        {
            var pc = new PcIdentity();
            foreach (var o in SystemInfo.Wmi("SELECT Manufacturer, Product, Version FROM Win32_BaseBoard"))
            {
                pc.BoardMaker = Clean(Str(o, "Manufacturer")); pc.BoardProduct = Clean(Str(o, "Product")); pc.BoardVersion = Clean(Str(o, "Version"));
                break;
            }
            foreach (var o in SystemInfo.Wmi("SELECT Manufacturer, Model, PCSystemType FROM Win32_ComputerSystem"))
            {
                pc.SystemMaker = Clean(Str(o, "Manufacturer")); pc.SystemModel = Clean(Str(o, "Model"));
                int t; if (int.TryParse(Str(o, "PCSystemType"), out t)) pc.PcSystemType = t;
                break;
            }
            // SystemFamily is missing before Windows 10: its own query, so the one above still works there.
            foreach (var o in SystemInfo.Wmi("SELECT SystemFamily FROM Win32_ComputerSystem")) { pc.SystemFamily = Clean(Str(o, "SystemFamily")); break; }
            foreach (var o in SystemInfo.Wmi("SELECT Version FROM Win32_ComputerSystemProduct")) { pc.ProductVersion = Clean(Str(o, "Version")); break; }
            foreach (var o in SystemInfo.Wmi("SELECT ChassisTypes FROM Win32_SystemEnclosure"))
            {
                try { var types = o["ChassisTypes"] as ushort[]; if (types != null) pc.ChassisTypes = types.Select(x => (int)x).ToArray(); } catch { }
                break;
            }
            foreach (var o in SystemInfo.Wmi("SELECT Manufacturer FROM Win32_Processor")) { pc.CpuMaker = Str(o, "Manufacturer").Trim(); break; }
            foreach (var o in SystemInfo.Wmi("SELECT SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS"))
            {
                pc.BiosVersion = Clean(Str(o, "SMBIOSBIOSVersion")); pc.BiosDate = ParseWmiDate(Str(o, "ReleaseDate"));
                break;
            }
            foreach (var o in SystemInfo.Wmi("SELECT Name, DriverVersion, DriverDate, PNPDeviceID FROM Win32_VideoController"))
            {
                var g = GpuFrom(Str(o, "Name"), Str(o, "DriverVersion"), Str(o, "DriverDate"), Str(o, "PNPDeviceID"));
                if (g != null) pc.Gpus.Add(g);
            }
            // NVIDIA and AMD cards before Intel graphics, which is usually the built-in one.
            pc.Gpus = pc.Gpus.OrderBy(g => g.Vendor == "Intel" ? 1 : 0).ToList();
            pc.Chipset = WithPackage(PickChipset(SystemInfo.Wmi("SELECT DeviceName, DriverVersion, DriverDate, DriverProviderName, HardWareID FROM Win32_PnPSignedDriver WHERE DeviceClass='SYSTEM'")
                .Select(o => new SignedDriver
                {
                    Device = Str(o, "DeviceName"), Version = Str(o, "DriverVersion"), Date = ParseWmiDate(Str(o, "DriverDate")),
                    Provider = Str(o, "DriverProviderName"), HardwareId = Str(o, "HardWareID"),
                })), InstalledApps());
            return pc;
        }

        /// <summary>Windows' installed apps list, 64-bit and 32-bit programs both. What can't be read is left out.</summary>
        static List<InstalledApp> InstalledApps()
        {
            var apps = new List<InstalledApp>();
            foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
            {
                try
                {
                    using (var hive = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                    using (var list = hive.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"))
                    {
                        if (list == null) continue;
                        foreach (string id in list.GetSubKeyNames())
                        {
                            try
                            {
                                using (var k = list.OpenSubKey(id))
                                    if (k != null) apps.Add(new InstalledApp { Name = Convert.ToString(k.GetValue("DisplayName"), CultureInfo.InvariantCulture) ?? "",
                                                                               Version = Convert.ToString(k.GetValue("DisplayVersion"), CultureInfo.InvariantCulture) ?? "" });
                            }
                            catch { }
                        }
                    }
                }
                catch { }
            }
            return apps;
        }

        static string Str(ManagementBaseObject o, string property)
        {
            try { return Convert.ToString(o[property], CultureInfo.InvariantCulture) ?? ""; }
            catch { return ""; }
        }
    }
}
