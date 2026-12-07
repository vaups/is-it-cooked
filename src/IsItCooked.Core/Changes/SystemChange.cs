// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Text.RegularExpressions;

namespace IsItCooked
{
    public enum ChangeKind { GpuDriver, Bios, WindowsUpgrade, WindowsUpdate }

    /// <summary>
    /// A dated change to the PC that can explain why crashes started or stopped: a GPU driver install, a BIOS update, a
    /// Windows upgrade or the monthly Windows updates. Shown as markers on the crash timeline and offered as "since" ranges.
    /// </summary>
    public sealed class SystemChange
    {
        public DateTime Time;
        public ChangeKind Kind;
        /// <summary>
        /// What changed, the same across versions: "gpu-10de-2702" (vendor and device id), "bios", "windows" or
        /// "windows-update". "Since" ranges store it.
        /// </summary>
        public string Key = "";
        /// <summary>Short name: "NVIDIA driver 621.47", "BIOS F13e", "Windows upgrade", "Windows updates".</summary>
        public string Name = "";
        /// <summary>One or two plain sentences for the report and tooltips.</summary>
        public string Detail = "";
        /// <summary>This is the driver, BIOS or Windows version in use now.</summary>
        public bool Current;
        /// <summary>The date is when Is It Cooked? first noticed the change, not when it happened.</summary>
        public bool Approximate;

        public const string WindowsKey = "windows", WindowsUpdateKey = "windows-update", BiosKey = "bios";

        /// <summary>The short word on the timeline marker.</summary>
        public string Marker
        {
            get
            {
                switch (Kind)
                {
                    case ChangeKind.GpuDriver: return "Driver";
                    case ChangeKind.Bios: return "BIOS";
                    case ChangeKind.WindowsUpgrade: return "Windows";
                    default: return "Update";
                }
            }
        }

        /// <summary>For "Since ..." labels: "NVIDIA driver 621.47 (Dec 6)", "the Windows upgrade (Jan 30, 2025)".</summary>
        public string SinceText(DateTime now)
        {
            string when = Dates.Short(Time, now);
            return Kind == ChangeKind.WindowsUpgrade ? "the Windows upgrade (" + when + ")" : Name + " (" + when + ")";
        }

        /// <summary>"NVIDIA driver 621.47 installed", "BIOS F13e first seen", "Windows upgraded": for a timeline column, which already gives the day.</summary>
        public string Short()
        {
            switch (Kind)
            {
                case ChangeKind.WindowsUpgrade: return "Windows upgraded";
                case ChangeKind.WindowsUpdate: return Name;
                default: return Name + (Approximate ? " first seen" : " installed");
            }
        }

        /// <summary>"NVIDIA driver 621.47 installed Dec 6, 02:27" and so on, for a tooltip or list line.</summary>
        public string Describe(DateTime now)
        {
            string when = Dates.Short(Time, now) + (Kind == ChangeKind.WindowsUpdate || Approximate ? "" : ", " + Time.ToString("HH:mm"));
            switch (Kind)
            {
                case ChangeKind.WindowsUpgrade: return "Windows upgraded " + when;
                case ChangeKind.WindowsUpdate: return Name + " " + when;
                default: return Name + (Approximate ? " first seen " : " installed ") + when;
            }
        }

        public override string ToString() { return Name + " " + Time.ToString("yyyy-MM-dd HH:mm"); }

        static readonly Regex GpuKey = new Regex("^gpu-[0-9a-f]{4}-[0-9a-f]{4}$");

        public static bool IsValidKey(string key)
        {
            return key == WindowsKey || key == BiosKey || GpuKey.IsMatch(key ?? "");
        }

        /// <summary>A "since" label for a change that hasn't been dated yet.</summary>
        public static string DescribeKey(string key)
        {
            if (key == WindowsKey) return "the Windows upgrade";
            if (key == BiosKey) return "the BIOS update";
            return "the GPU driver";
        }
    }

    /// <summary>Names for graphics drivers.</summary>
    public static class GpuDrivers
    {
        static readonly Regex VenDev = new Regex(@"VEN_([0-9A-F]{4})&DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase);

        /// <summary>"gpu-10de-2702" for "PCI\VEN_10DE&amp;DEV_2702&amp;...", or null.</summary>
        public static string Key(string pnpId)
        {
            var m = VenDev.Match(pnpId ?? "");
            return m.Success ? ("gpu-" + m.Groups[1].Value + "-" + m.Groups[2].Value).ToLowerInvariant() : null;
        }

        /// <summary>"NVIDIA", "AMD", "Intel", or "GPU" for anyone else.</summary>
        public static string Vendor(string pnpId)
        {
            var m = VenDev.Match(pnpId ?? "");
            switch (m.Success ? m.Groups[1].Value.ToUpperInvariant() : "")
            {
                case "10DE": return "NVIDIA";
                case "1002": return "AMD";
                case "8086": return "Intel";
                default: return "GPU";
            }
        }

        /// <summary>
        /// The version people know. NVIDIA's own number is hidden in the Windows one: 32.0.16.2147 is 621.47 (the last five
        /// digits). Other vendors' numbers stay as Windows shows them.
        /// </summary>
        public static string FriendlyVersion(string vendor, string version)
        {
            var parts = (version ?? "").Trim().Split('.');
            int a, b;
            if (vendor == "NVIDIA" && parts.Length == 4 && int.TryParse(parts[2], out a) && int.TryParse(parts[3], out b) && b < 10000)
            {
                int n = (a % 10) * 10000 + b;
                return (n / 100) + "." + (n % 100).ToString("00");
            }
            return (version ?? "").Trim();
        }

        /// <summary>"NVIDIA driver 621.47", "AMD driver 32.0.12033.1030".</summary>
        public static string Name(string vendor, string version) { return vendor + " driver " + FriendlyVersion(vendor, version); }

        /// <summary>Drivers that come with Windows (Microsoft Basic Display Adapter and the like) are not "a driver update".</summary>
        public static bool IsInbox(string version) { return (version ?? "").Trim().StartsWith("10.0.", StringComparison.Ordinal); }
    }
}
