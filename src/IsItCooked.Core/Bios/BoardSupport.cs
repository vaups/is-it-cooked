// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    /// <summary>
    /// How to turn what Windows reports into the model name each maker's site wants, and which of the maker's pages in
    /// <see cref="LinkTable.BiosPages"/> to open. A page is opened only when the user clicks, and the app never downloads
    /// or flashes anything itself.
    /// </summary>
    public static class BoardSupport
    {
        static IReadOnlyList<LinkEntry> Links { get { return LinkTable.BiosPages; } }
        const string BiosPurpose = LinkTable.BiosPurpose, SearchPurpose = LinkTable.SupportSearchPurpose;

        /// <summary>The vendors in the table.</summary>
        public static IEnumerable<string> Vendors { get { return Links.Select(l => l.Vendor).Distinct(); } }

        /// <summary>"ASUS" for "ASUSTeK COMPUTER INC.", "MSI" for "Micro-Star International Co., Ltd." and so on; null for others.</summary>
        public static string VendorOf(string manufacturer)
        {
            string m = (manufacturer ?? "").Trim();
            if (m.Length == 0) return null;
            if (Regex.IsMatch(m, @"^ASUS", RegexOptions.IgnoreCase)) return "ASUS";
            if (Regex.IsMatch(m, @"Micro-Star|^MSI\b", RegexOptions.IgnoreCase)) return "MSI";
            if (Regex.IsMatch(m, @"Gigabyte|^AORUS\b", RegexOptions.IgnoreCase)) return "Gigabyte";
            if (Regex.IsMatch(m, @"^ASRock", RegexOptions.IgnoreCase)) return "ASRock";
            if (Regex.IsMatch(m, @"^(Dell|Alienware)\b", RegexOptions.IgnoreCase)) return "Dell";
            if (Regex.IsMatch(m, @"^(HP|Hewlett)\b", RegexOptions.IgnoreCase)) return "HP";
            if (Regex.IsMatch(m, @"^Lenovo\b", RegexOptions.IgnoreCase)) return "Lenovo";
            if (Regex.IsMatch(m, @"^Acer\b", RegexOptions.IgnoreCase)) return "Acer";
            return null;
        }

        static readonly Regex MsiCode = new Regex(@"\s*\(MS-[0-9A-Z]+\)\s*$", RegexOptions.IgnoreCase);

        /// <summary>"MAG B550 TOMAHAWK" for "MAG B550 TOMAHAWK (MS-7C91)": MSI adds its board code in brackets.</summary>
        public static string WithoutMsiCode(string product) { return MsiCode.Replace(PcIdentity.Clean(product), ""); }

        /// <summary>"MAG-B550-TOMAHAWK" for "MAG B550 TOMAHAWK (MS-7C91)", as in msi.com/Motherboard/MAG-B550-TOMAHAWK.
        /// Null for a bare board code ("MS-7C91"), which has no page.</summary>
        public static string MsiSlug(string product)
        {
            string name = WithoutMsiCode(product);
            if (name.Length == 0 || Regex.IsMatch(name, @"^MS-[0-9A-Z]+$", RegexOptions.IgnoreCase)) return null;
            string slug = Regex.Replace(name.Replace("(", " ").Replace(")", " "), @"[\s_]+", "-");
            return Regex.Replace(slug, "-{2,}", "-").Trim('-');
        }

        /// <summary>"Z390 AORUS PRO" for "Z390 AORUS PRO-CF": older Gigabyte boards add "-CF" (CrossFire), which the site doesn't use.</summary>
        public static string GigabyteModel(string product)
        {
            return Regex.Replace(PcIdentity.Clean(product), @"-CF$", "", RegexOptions.IgnoreCase);
        }

        /// <summary>"21HM" for "21HMCTO1WW": the machine type, the first four characters of a Lenovo model number. Null otherwise.</summary>
        public static string LenovoMachineType(string model)
        {
            var m = Regex.Match(PcIdentity.Clean(model), @"^([0-9A-Z]{4})([0-9A-Z]{6})?$", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
        }

        /// <summary>"AN515-57" for "Nitro AN515-57": the model code Acer's site wants. Null when there isn't one.</summary>
        public static string AcerModel(string model)
        {
            var m = Regex.Match(PcIdentity.Clean(model), @"\b([A-Z]{1,4}\d{0,4}[A-Z]{0,2}-\d{2,4}[A-Z0-9]*)\b", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : null;
        }

        /// <summary>The page the "BIOS downloads" button opens, before the click: which vendor, and whether it needs the
        /// service tag (so the button can say so). Null when there's nothing to open.</summary>
        public static LinkEntry Plan(PcIdentity pc)
        {
            string vendor = pc == null ? null : pc.Vendor;
            if (vendor == null) return null;
            var values = Values(pc, vendor);
            foreach (var l in Links.Where(l => l.Vendor == vendor && l.Purpose == BiosPurpose))
                if (CanFill(l.Url, values, true)) return l;
            return Links.FirstOrDefault(l => l.Vendor == vendor && l.Purpose == SearchPurpose && CanFill(l.Url, values, false));
        }

        /// <summary>True when the page sends the serial number (service tag) to the vendor.</summary>
        public static bool UsesSerial(LinkEntry link) { return link != null && link.Url.Contains("{serial}"); }

        /// <summary>
        /// The page to open for this PC's BIOS. <paramref name="serial"/> is called only if that page needs the service tag
        /// (call it from the click handler: the serial is read then, put in the address and forgotten). A missing or
        /// odd-looking serial falls back to the vendor's search. Null when there's nothing to open.
        /// </summary>
        public static string BiosPage(PcIdentity pc, Func<string> serial)
        {
            var link = Plan(pc);
            if (link == null) return null;
            var values = Values(pc, link.Vendor);
            if (UsesSerial(link))
            {
                string tag = ServiceTag.Clean(serial == null ? null : serial());
                if (tag != null) values["serial"] = tag;
                else link = Links.FirstOrDefault(l => l.Vendor == link.Vendor && l.Purpose == SearchPurpose);
                if (link == null) return null;
            }
            return Fill(link.Url, values);
        }

        /// <summary>What the placeholders stand for on this PC (never the serial, which comes only on click).</summary>
        static Dictionary<string, string> Values(PcIdentity pc, string vendor)
        {
            var v = new Dictionary<string, string>();
            Action<string, string> set = (k, x) => { if (!string.IsNullOrWhiteSpace(x)) v[k] = x.Trim(); };
            string query = pc.IsOem ? pc.SystemModel : pc.BoardProduct;
            switch (vendor)
            {
                case "ASUS":
                    // Boards and laptops alike: the board name is the model (ROG STRIX B650E-F GAMING WIFI, GA402RJ).
                    set("model", pc.BoardProduct.Length > 0 ? pc.BoardProduct : null);
                    query = pc.BoardProduct.Length > 0 ? pc.BoardProduct : pc.ModelName;
                    break;
                case "MSI":
                    if (!pc.IsOem) set("model", MsiSlug(pc.BoardProduct));
                    query = pc.IsOem ? pc.ModelName : WithoutMsiCode(pc.BoardProduct);
                    break;
                case "Gigabyte":
                    query = pc.IsOem ? pc.ModelName : GigabyteModel(pc.BoardProduct);
                    break;
                case "ASRock":
                    set("model", pc.BoardProduct);
                    set("platform", pc.Platform);
                    break;
                case "Lenovo":
                    set("model", LenovoMachineType(pc.SystemModel));
                    query = LenovoMachineType(pc.SystemModel) ?? pc.ModelName;
                    break;
                case "Acer":
                    set("model", AcerModel(pc.SystemModel) ?? AcerModel(pc.ModelName));
                    query = pc.ModelName;
                    break;
                default:
                    query = pc.ModelName;
                    break;
            }
            set("query", query);
            if (UsesSerialPlaceholder(vendor)) v["serial"] = "";   // filled on click
            return v;
        }

        static bool UsesSerialPlaceholder(string vendor) { return Links.Any(l => l.Vendor == vendor && l.Url.Contains("{serial}")); }

        static readonly Regex Placeholder = new Regex(@"\{([a-z]+)\}");

        static bool CanFill(string pattern, IDictionary<string, string> values, bool serialLater)
        {
            return Placeholder.Matches(pattern).Cast<Match>().All(m =>
            {
                string k = m.Groups[1].Value, x;
                if (k == "serial") return serialLater && values.ContainsKey(k);
                return values.TryGetValue(k, out x) && x.Length > 0;
            });
        }

        /// <summary>The pattern with each placeholder replaced by its value, escaped for a URL. Null if one is missing.</summary>
        public static string Fill(string pattern, IDictionary<string, string> values)
        {
            bool missing = false;
            string url = Placeholder.Replace(pattern, m =>
            {
                string x;
                if (values == null || !values.TryGetValue(m.Groups[1].Value, out x) || string.IsNullOrWhiteSpace(x)) { missing = true; return ""; }
                return Uri.EscapeDataString(x.Trim());
            });
            return missing ? null : url;
        }

        /// <summary>"msi.com" for an msi.com page: for the button's tooltip.</summary>
        public static string Site(LinkEntry link)
        {
            if (link == null) return "";
            string host = new Uri(Placeholder.Replace(link.Url, "x")).Host;
            return host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host.Substring(4) : host;
        }
    }

    /// <summary>
    /// The serial number (Dell calls it the service tag). Read only when the user clicks a button that needs it, put in
    /// that one address, and never kept, shown or logged.
    /// </summary>
    public static class ServiceTag
    {
        /// <summary>Reads it from the BIOS now. Null when there isn't a real one.</summary>
        public static string Read()
        {
            foreach (var o in SystemInfo.Wmi("SELECT SerialNumber FROM Win32_BIOS"))
            {
                try { return Clean(Convert.ToString(o["SerialNumber"], CultureInfo.InvariantCulture)); }
                catch { return null; }
            }
            return null;
        }

        /// <summary>The serial if it looks like one (letters and digits, 5 to 20 of them); null for "Default string",
        /// "To be filled by O.E.M." and the like, and for anything that could change the address it goes into.</summary>
        public static string Clean(string serial)
        {
            string s = (serial ?? "").Trim();
            if (PcIdentity.IsPlaceholder(s) || !Regex.IsMatch(s, @"^[A-Za-z0-9]{5,20}$")) return null;
            if (s.Distinct().Count() == 1) return null;   // 00000000, 11111111
            return s.ToUpperInvariant();
        }
    }
}
