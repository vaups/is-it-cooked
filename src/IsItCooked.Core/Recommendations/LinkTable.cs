// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;

namespace IsItCooked
{
    /// <summary>One official page the app can open, and when a person last checked it.</summary>
    public sealed class LinkEntry
    {
        /// <summary>Who runs the page: "NVIDIA", "Samsung", "Microsoft".</summary>
        public string Vendor { get; }
        /// <summary>What it is for: "GPU driver", "Drive tool", "Stop code 0x124".</summary>
        public string Purpose { get; }
        /// <summary>The button text, 1-3 words.</summary>
        public string Label { get; }
        public string Url { get; }
        /// <summary>The day the link was last opened and found right, as "2026-12-06".</summary>
        public string Checked { get; }

        public LinkEntry(string vendor, string purpose, string label, string url, string @checked)
        {
            Vendor = vendor; Purpose = purpose; Label = label; Url = url; Checked = @checked;
        }

        public override string ToString() { return Vendor + " " + Purpose + ": " + Url; }
    }

    /// <summary>
    /// Every web page a finding or the BIOS &amp; drivers page can send people to, in one reviewed list. Official vendor
    /// and project pages only: no affiliate links, tracking parameters or mirrors. Each link is opened by hand before it
    /// goes in (set Checked to that day); .\build.ps1 -CheckLinks checks them all again. The app itself never goes online
    /// to check them.
    /// </summary>
    public static class LinkTable
    {
        public const string GpuDriverPurpose = "GPU driver", ChipsetPurpose = "Chipset driver", DriveToolPurpose = "Drive tool",
            StopCodePurpose = "Stop code", BiosPurpose = "BIOS downloads", SupportSearchPurpose = "Support search";

        // Microsoft Learn and Support pages without a language in the path open in the reader's own language.
        const string Learn = "https://learn.microsoft.com/windows-hardware/drivers/debugger/";
        const string Day = "2026-12-06";

        public static readonly LinkEntry Ddu = new LinkEntry("Wagnardsoft", "Driver remover (Display Driver Uninstaller)", "DDU",
            "https://www.wagnardsoft.com/display-driver-uninstaller-ddu", Day);
        public static readonly LinkEntry MemTest86Plus = new LinkEntry("Memtest86+", "Memory test that starts from USB", "MemTest86+",
            "https://www.memtest.org/", Day);
        public static readonly LinkEntry StopCodes = new LinkEntry("Microsoft", "Stop code reference", "Stop codes",
            Learn + "bug-check-code-reference2", Day);
        public static readonly LinkEntry FreeUpSpace = new LinkEntry("Microsoft", "Free up drive space", "Free up space",
            "https://support.microsoft.com/windows/experience/storage-filemanagement/free-up-drive-space-in-windows", Day);
        public static readonly LinkEntry UninstallApps = new LinkEntry("Microsoft", "Uninstall apps", "Uninstall apps",
            "https://support.microsoft.com/windows/apps/uninstall-or-remove-apps-and-programs-in-windows", Day);

        static readonly LinkEntry[] Drivers =
        {
            new LinkEntry("NVIDIA", GpuDriverPurpose, "GPU driver", "https://www.nvidia.com/en-us/drivers/", Day),
            new LinkEntry("AMD", GpuDriverPurpose, "GPU driver", "https://www.amd.com/en/support/download/drivers.html", Day),
            // Intel's Driver & Support Assistant finds the right driver for every Intel GPU, old integrated ones included.
            new LinkEntry("Intel", GpuDriverPurpose, "GPU driver", "https://www.intel.com/content/www/us/en/support/detect.html", Day),
            new LinkEntry("AMD", ChipsetPurpose, "Chipset driver", "https://www.amd.com/en/resources/support-articles/faqs/CHIPSET-INSTALL.html", Day),
            new LinkEntry("Intel", ChipsetPurpose, "Chipset driver", "https://www.intel.com/content/www/us/en/download/19347/chipset-inf-utility.html", Day),
        };

        /// <summary>Each maker's own tool for health, firmware updates and self-tests. The vendor names match <see cref="Vendors.DriveMaker"/>.</summary>
        static readonly LinkEntry[] DriveTools =
        {
            new LinkEntry("Samsung", DriveToolPurpose, "Samsung Magician", "https://semiconductor.samsung.com/consumer-storage/support/tools/", Day),
            new LinkEntry("WD / SanDisk", DriveToolPurpose, "SanDisk Dashboard", "https://support-en.sandisk.com/app/answers/detailweb/a_id/31759", Day),
            new LinkEntry("Crucial", DriveToolPurpose, "Storage Executive", "https://www.crucial.com/support/storage-executive", Day),
            new LinkEntry("Kingston", DriveToolPurpose, "Kingston SSD Manager", "https://www.kingston.com/en/support/technical/ssdmanager", Day),
            new LinkEntry("Seagate", DriveToolPurpose, "SeaTools", "https://www.seagate.com/support/downloads/seatools/", Day),
            new LinkEntry("SK hynix", DriveToolPurpose, "Drive Manager", "https://ssd.skhynix.com/download/", Day),
            new LinkEntry("Solidigm / Intel", DriveToolPurpose, "Solidigm Storage Tool", "https://www.solidigm.com/support-page/drivers-downloads/ka-00085.html", Day),
            new LinkEntry("KIOXIA", DriveToolPurpose, "SSD Utility", "https://europe.kioxia.com/en-europe/personal/software/ssd-utility.html", Day),
        };

        /// <summary>
        /// Where each maker keeps its BIOS downloads, as address patterns that <see cref="BoardSupport"/> fills with
        /// {model}, {query}, {platform} or {serial}. For each maker the first BIOS page whose placeholders can be filled is
        /// used, otherwise its search. The vendor names match <see cref="BoardSupport.VendorOf"/>. Models each pattern was
        /// opened with on the Checked date (<see cref="BiosSamples"/> keeps them for the link check):
        /// <list type="bullet">
        /// <item>ASUS: ROG STRIX B650E-F GAMING WIFI, TUF GAMING X570-PLUS (WI-FI), PRIME B550M-A, and the laptops GA402RJ and
        ///   X515EA (their board name is the model code). Search: PRIME B550M-A.</item>
        /// <item>MSI: MAG-B550-TOMAHAWK, MPG-X570-GAMING-PLUS, MAG-B650-TOMAHAWK-WIFI (an unknown name gives a 404). Search:
        ///   MAG B550 TOMAHAWK.</item>
        /// <item>Gigabyte: search only. Model pages need the board revision ("-rev-10", sometimes "-rev-10-11"), which most
        ///   boards report as "x.x", and a wrong one is a 404. The search lists every revision with its BIOS link, so the
        ///   user picks the one printed on the board. Checked: X870 AORUS ELITE WIFI7 ICE (Rev. 1.0/1.1 and 1.2), X570 AORUS
        ///   ELITE, B650 AORUS ELITE AX.</item>
        /// <item>ASRock: AMD/B650M Pro RS, AMD/B550M Steel Legend, Intel/Z790 Pro RS (the platform must match: Intel/B650M
        ///   Pro RS is a 404). Search: B650M Pro RS.</item>
        /// <item>Dell: service tag page (the route opens a product for any tag). Model pages need a suffix Windows doesn't
        ///   give (optiplex-7090 fails, xps-15-9530 works), so the model only goes to search. Search: OptiPlex 7090,
        ///   Latitude 5440.</item>
        /// <item>HP: search only. Model pages carry HP's own product number (hp-pavilion-laptop-pc-15-eg0000/35719379), so
        ///   the driver finder opens and asks for the model.</item>
        /// <item>Lenovo: machine types 21HM (ThinkPad X1 Carbon Gen 11), 82H8 (IdeaPad 3 15ITL6), 12E3 (ThinkCentre M70q
        ///   Gen 4) open their BIOS list. Search: 21HM.</item>
        /// <item>Acer: AN515-57, A515-54G, SF314-512 (needs a region in the path; without one it's a 404).</item>
        /// </list>
        /// </summary>
        public static readonly IReadOnlyList<LinkEntry> BiosPages = new[]
        {
            Bios("ASUS", "https://www.asus.com/supportonly/{model}/helpdesk_bios/"),
            Search("ASUS", "https://www.asus.com/searchresult?searchType=support&searchKey={query}"),
            Bios("MSI", "https://www.msi.com/Motherboard/{model}/support#bios"),
            Search("MSI", "https://www.msi.com/search/{query}"),
            Search("Gigabyte", "https://www.gigabyte.com/search?keyword={query}"),
            Bios("ASRock", "https://www.asrock.com/mb/{platform}/{model}/index.asp#BIOS"),
            Search("ASRock", "https://www.asrock.com/support/index.asp?Model={query}"),
            Bios("Dell", "https://www.dell.com/support/home/product-support/servicetag/{serial}/drivers"),
            Search("Dell", "https://www.dell.com/support/search#q={query}"),
            Search("HP", "https://support.hp.com/drivers"),
            Bios("Lenovo", "https://pcsupport.lenovo.com/products/{model}/downloads/driver-list/component?name=BIOS%2FUEFI"),
            Search("Lenovo", "https://pcsupport.lenovo.com/search?query={query}"),
            Bios("Acer", "https://www.acer.com/us-en/support/product-support/{model}"),
            Search("Acer", "https://www.acer.com/us-en/support/drivers-and-manuals"),
        };

        /// <summary>The placeholders a BIOS page pattern may use.</summary>
        public static readonly IReadOnlyList<string> BiosPlaceholders = new[] { "{model}", "{query}", "{platform}", "{serial}" };

        /// <summary>A real board or PC from the list above for each maker, to fill the patterns for the link check.</summary>
        static readonly Dictionary<string, Dictionary<string, string>> BiosSamples = new Dictionary<string, Dictionary<string, string>>
        {
            { "ASUS", new Dictionary<string, string> { { "model", "ROG STRIX B650E-F GAMING WIFI" }, { "query", "PRIME B550M-A" } } },
            { "MSI", new Dictionary<string, string> { { "model", "MAG-B550-TOMAHAWK" }, { "query", "MAG B550 TOMAHAWK" } } },
            { "Gigabyte", new Dictionary<string, string> { { "query", "X570 AORUS ELITE" } } },
            { "ASRock", new Dictionary<string, string> { { "platform", "AMD" }, { "model", "B650M Pro RS" }, { "query", "B650M Pro RS" } } },
            { "Dell", new Dictionary<string, string> { { "query", "OptiPlex 7090" } } },
            { "Lenovo", new Dictionary<string, string> { { "model", "21HM" }, { "query", "21HM" } } },
            { "Acer", new Dictionary<string, string> { { "model", "AN515-57" } } },
        };

        /// <summary>
        /// Each BIOS page filled with a real model, for the link check. The service tag page is left out: it needs a real
        /// PC's serial number, which the check has no business sending.
        /// </summary>
        public static IEnumerable<string> BiosPageSamples()
        {
            foreach (var l in BiosPages)
            {
                Dictionary<string, string> values;
                BiosSamples.TryGetValue(l.Vendor, out values);
                string url = BoardSupport.Fill(l.Url, values);
                if (url != null) yield return url;
            }
        }

        static LinkEntry Bios(string vendor, string url) { return new LinkEntry(vendor, BiosPurpose, "BIOS downloads", url, Day); }
        static LinkEntry Search(string vendor, string url) { return new LinkEntry(vendor, SupportSearchPurpose, "BIOS downloads", url, Day); }

        /// <summary>
        /// Microsoft's page for each stop code that <see cref="BugChecks"/> names. The addresses can't be worked out from the
        /// code (the number of dashes varies), so each is copied from Microsoft's bug check and live dump reference pages.
        /// </summary>
        static readonly Dictionary<uint, string> StopCodePages = new Dictionary<uint, string>
        {
            { 0x0A, "bug-check-0xa--irql-not-less-or-equal" }, { 0x19, "bug-check-0x19--bad-pool-header" },
            { 0x1A, "bug-check-0x1a--memory-management" }, { 0x1E, "bug-check-0x1e--kmode-exception-not-handled" },
            { 0x24, "bug-check-0x24--ntfs-file-system" }, { 0x3B, "bug-check-0x3b--system-service-exception" },
            { 0x3D, "bug-check-0x3d--interrupt-exception-not-handled" }, { 0x4E, "bug-check-0x4e--pfn-list-corrupt" },
            { 0x50, "bug-check-0x50--page-fault-in-nonpaged-area" }, { 0x7A, "bug-check-0x7a--kernel-data-inpage-error" },
            { 0x7B, "bug-check-0x7b--inaccessible-boot-device" }, { 0x7E, "bug-check-0x7e--system-thread-exception-not-handled" },
            { 0x7F, "bug-check-0x7f--unexpected-kernel-mode-trap" }, { 0x8E, "bug-check-0x8e--kernel-mode-exception-not-handled" },
            { 0x9F, "bug-check-0x9f--driver-power-state-failure" }, { 0xA0, "bug-check-0xa0--internal-power-error" },
            { 0xBE, "bug-check-0xbe--attempted-write-to-readonly-memory" },
            { 0xC2, "bug-check-0xc2--bad-pool-caller" }, { 0xC5, "bug-check-0xc5--driver-corrupted-expool" },
            { 0xD1, "bug-check-0xd1--driver-irql-not-less-or-equal" }, { 0xEF, "bug-check-0xef--critical-process-died" },
            { 0xF4, "bug-check-0xf4--critical-object-termination" }, { 0xFC, "bug-check-0xfc---attempted-execute-of-noexecute-memory" },
            { 0x101, "bug-check-0x101---clock-watchdog-timeout" }, { 0x109, "bug-check-0x109---critical-structure-corruption" },
            { 0x113, "bug-check-0x113---video-dxgkrnl-fatal-error" }, { 0x116, "bug-check-0x116---video-tdr-failure" },
            { 0x117, "bug-check-0x117---video-tdr-timeout-detected" }, { 0x119, "bug-check-0x119---video-scheduler-internal-error" },
            { 0x124, "bug-check-0x124---whea-uncorrectable-error" }, { 0x12B, "bug-check-0x12b---faulty-hardware-corrupted-page" },
            { 0x133, "bug-check-0x133-dpc-watchdog-violation" }, { 0x139, "bug-check-0x139--kernel-security-check-failure" },
            { 0x13A, "bug-check-0x13a--kernel-mode-heap-corruption" }, { 0x141, "bug-check-0x141---video-engine-timeout-detected" },
            { 0x144, "bug-check-0x144--bugcode-usb3-driver" }, { 0x154, "bug-check-0x154--unexpected-store-exception" },
            { 0x18B, "bug-check-0x18b--secure-kernel-error" }, { 0x193, "bug-check-0x193--video-dxgkrnl-livedump" },
            { 0x1A8, "bug-check-0x1a8--video-dxgkrnl-black-screen-livedump" }, { 0x1B0, "bug-check-0x1b0--video-miniport-failed-livedump" },
            { 0x1B8, "bug-check-0x1b8--video-miniport-black-screen-livedump" }, { 0x1C8, "bug-check-0x1c8--manually-initiated-power-button-hold" },
            { 0x20001, "bug-check-0x20001--hypervisor-error" }, { 0xC000021A, "bug-check-0xc000021a--winlogin-fatal-error" },
        };

        static readonly Dictionary<uint, LinkEntry> StopCodeLinks = StopCodePages.ToDictionary(
            kv => kv.Key, kv => new LinkEntry("Microsoft", StopCodePurpose + " " + Hex(kv.Key), StopCodePurpose + " " + Hex(kv.Key), Learn + kv.Value, Day));

        /// <summary>Every fixed link, for the link check and the tests. The BIOS pages are patterns: see <see cref="BiosPageSamples"/>.</summary>
        public static IEnumerable<LinkEntry> All
        {
            get
            {
                return new[] { Ddu, MemTest86Plus, StopCodes, FreeUpSpace, UninstallApps }
                    .Concat(Drivers).Concat(DriveTools).Concat(StopCodeLinks.OrderBy(kv => kv.Key).Select(kv => kv.Value));
            }
        }

        /// <summary>
        /// Whether a button may open this: an https page, Steam's "verify game files" (steam://validate/&lt;app id&gt;), or a
        /// page of Windows Settings (ms-settings:). Anything else is a bug, not something to open.
        /// </summary>
        public static bool CanOpen(string target)
        {
            if (string.IsNullOrEmpty(target)) return false;
            if (target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return true;
            return System.Text.RegularExpressions.Regex.IsMatch(target, @"^(steam://validate/\d+|ms-settings:[a-z0-9-]+)$");
        }

        /// <summary>Steam checks the game's files and fixes any that are broken or missing. Changes nothing else.</summary>
        public static string SteamValidate(int appId) { return "steam://validate/" + appId; }

        /// <summary>"0x124", as Windows and Microsoft's pages write stop codes.</summary>
        public static string Hex(uint code) { return "0x" + code.ToString("X"); }

        /// <summary>The driver download page for "NVIDIA", "AMD" or "Intel" graphics, or null.</summary>
        public static LinkEntry GpuDriver(string gpuVendor) { return Find(Drivers, gpuVendor, GpuDriverPurpose); }

        /// <summary>The chipset driver page for an "AMD" or "Intel" CPU, or null.</summary>
        public static LinkEntry ChipsetDriver(string cpuVendor) { return Find(Drivers, cpuVendor, ChipsetPurpose); }

        /// <summary>The maker's drive tool for a disk name such as "Disk 0: Samsung SSD 980 PRO 1TB (fw 5B2QGXA7)", or null.</summary>
        public static LinkEntry DriveTool(string disk) { return Find(DriveTools, Vendors.DriveMaker(disk), DriveToolPurpose); }

        /// <summary>Microsoft's page for this stop code, or the list of all stop codes when it has none of its own.</summary>
        public static LinkEntry StopCode(uint code)
        {
            LinkEntry link;
            if (StopCodeLinks.TryGetValue(code, out link)) return link;
            if (StopCodeLinks.TryGetValue(code & 0x0FFFFFFF, out link)) return link;   // 0x1000007E is 0x7E
            return StopCodes;
        }

        static LinkEntry Find(IEnumerable<LinkEntry> list, string vendor, string purpose)
        {
            if (string.IsNullOrEmpty(vendor)) return null;
            return list.FirstOrDefault(l => l.Purpose == purpose && string.Equals(l.Vendor, vendor, StringComparison.OrdinalIgnoreCase));
        }
    }
}
