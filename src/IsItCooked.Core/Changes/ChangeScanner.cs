// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace IsItCooked
{
    /// <summary>
    /// Reads when the GPU driver, BIOS and Windows last changed. Everything is read-only, except the app's own "first seen"
    /// notes under HKCU\Software\IsItCooked\Seen (the uninstaller removes them with the rest of that key).
    /// </summary>
    public static class ChangeScanner
    {
        public const string SeenPath = AppSettings.RegistryPath + @"\Seen";
        const string InfFolder = @"C:\Windows\INF";

        /// <summary>All known changes, oldest first. Notes the GPU driver and BIOS versions in use now if they are new.</summary>
        public static List<SystemChange> Scan(DateTime now)
        {
            var seen = LoadSeen();
            var added = new Dictionary<string, string>();
            var changes = new List<SystemChange>();

            var gpus = Gpus();
            List<DriverInstall> installs = null;
            foreach (var gpu in gpus)
            {
                string key = GpuDrivers.Key(gpu.PnpId);
                if (FirstSeen.Record(seen, key, gpu.Version, now)) added[key + "|" + gpu.Version] = seen[key + "|" + gpu.Version];
                if (installs == null) installs = SetupLogInstalls();
                changes.AddRange(ChangeHistory.Gpu(gpu, installs, seen));
            }

            string bios = null;
            foreach (var o in SystemInfo.Wmi("SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                bios = Convert.ToString(o["SMBIOSBIOSVersion"], CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(bios))
            {
                bios = bios.Trim();
                if (FirstSeen.Record(seen, SystemChange.BiosKey, bios, now)) added[SystemChange.BiosKey + "|" + bios] = seen[SystemChange.BiosKey + "|" + bios];
                changes.AddRange(ChangeHistory.Bios(seen, bios));
            }

            changes.AddRange(ChangeHistory.Windows(Windows()));
            SaveSeen(added);
            return changes.OrderBy(c => c.Time).ToList();
        }

        /// <summary>Graphics cards on the PCI bus (not remote-desktop or virtual display adapters).</summary>
        static List<GpuState> Gpus()
        {
            var list = new List<GpuState>();
            foreach (var o in SystemInfo.Wmi("SELECT Name, DriverVersion, InfFilename, PNPDeviceID FROM Win32_VideoController"))
            {
                var g = new GpuState
                {
                    Name = Convert.ToString(o["Name"], CultureInfo.InvariantCulture) ?? "",
                    PnpId = Convert.ToString(o["PNPDeviceID"], CultureInfo.InvariantCulture) ?? "",
                    Version = (Convert.ToString(o["DriverVersion"], CultureInfo.InvariantCulture) ?? "").Trim(),
                };
                if (!g.PnpId.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) || GpuDrivers.Key(g.PnpId) == null) continue;
                string inf = Convert.ToString(o["InfFilename"], CultureInfo.InvariantCulture);
                try
                {
                    // oemNN.inf is created when the driver package is added to Windows.
                    if (!string.IsNullOrEmpty(inf) && inf.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
                    {
                        var f = new FileInfo(Path.Combine(InfFolder, inf));
                        if (f.Exists && inf.StartsWith("oem", StringComparison.OrdinalIgnoreCase)) g.InfTime = f.CreationTime;
                    }
                }
                catch { }
                list.Add(g);
            }
            return list;
        }

        /// <summary>Graphics driver installs from Windows' device setup logs (the current one and the older, renamed ones).</summary>
        static List<DriverInstall> SetupLogInstalls()
        {
            var all = new List<DriverInstall>();
            string[] files;
            try { files = Directory.GetFiles(InfFolder, "setupapi.dev*.log"); } catch { return all; }
            foreach (var file in files)
            {
                try
                {
                    using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var r = new StreamReader(s))
                        all.AddRange(SetupApiLog.GraphicsInstalls(Lines(r)));
                }
                catch { }
            }
            return all;
        }

        static IEnumerable<string> Lines(TextReader r)
        {
            string line;
            while ((line = r.ReadLine()) != null) yield return line;
        }

        static readonly Regex UpdatedOn = new Regex(@"Updated on (.+)\)", RegexOptions.IgnoreCase);

        static WindowsState Windows()
        {
            var w = new WindowsState();
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("InstallDate");
                        if (v is int && (int)v != 0) w.InstallDate = DateTimeOffset.FromUnixTimeSeconds(unchecked((uint)(int)v)).LocalDateTime;
                        w.Now = Describe(k);
                    }
                }
            }
            catch { }
            try
            {
                using (var setup = Registry.LocalMachine.OpenSubKey(@"SYSTEM\Setup"))
                {
                    if (setup != null)
                        foreach (var name in setup.GetSubKeyNames().Where(n => n.StartsWith("Source OS", StringComparison.OrdinalIgnoreCase)))
                        {
                            var m = UpdatedOn.Match(name);
                            DateTime t;
                            if (!m.Success || !ParseDate(m.Groups[1].Value, out t)) continue;
                            using (var k = setup.OpenSubKey(name)) w.Upgrades.Add(new KeyValuePair<DateTime, string>(t, k == null ? "an older Windows" : Describe(k)));
                        }
                }
            }
            catch { }
            foreach (var o in SystemInfo.Wmi("SELECT HotFixID, InstalledOn FROM Win32_QuickFixEngineering"))
            {
                DateTime t;
                string id = Convert.ToString(o["HotFixID"], CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(id) && ParseInstalledOn(Convert.ToString(o["InstalledOn"], CultureInfo.InvariantCulture), out t))
                    w.Updates.Add(new KeyValuePair<DateTime, string>(t, id));
            }
            return w;
        }

        /// <summary>"Windows 11 Pro 26H2 (build 26300.9974)" from a CurrentVersion-style key.</summary>
        static string Describe(RegistryKey k)
        {
            string product = Convert.ToString(k.GetValue("ProductName"), CultureInfo.InvariantCulture) ?? "Windows";
            string build = Convert.ToString(k.GetValue("CurrentBuild"), CultureInfo.InvariantCulture) ?? "";
            string display = Convert.ToString(k.GetValue("DisplayVersion") ?? k.GetValue("ReleaseId"), CultureInfo.InvariantCulture) ?? "";
            object ubr = k.GetValue("UBR");
            int b;
            // Windows 11 still calls itself "Windows 10" in this key.
            if (int.TryParse(build, out b) && b >= 22000) product = product.Replace("Windows 10", "Windows 11");
            return (product + " " + display).Trim() + (build.Length > 0 ? " (build " + build + (ubr is int ? "." + ubr : "") + ")" : "");
        }

        static bool ParseDate(string s, out DateTime t)
        {
            return DateTime.TryParse(s, CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out t) ||
                   DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out t) ||
                   DateTime.TryParse(s, CultureInfo.CurrentCulture, DateTimeStyles.None, out t);
        }

        /// <summary>Win32_QuickFixEngineering gives "12/6/2026", or now and then a hex FILETIME.</summary>
        public static bool ParseInstalledOn(string s, out DateTime t)
        {
            t = DateTime.MinValue;
            s = (s ?? "").Trim();
            if (s.Length == 0) return false;
            long ft;
            if (s.Length >= 15 && long.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ft))
            {
                try { t = DateTime.FromFileTime(ft).Date; return true; } catch { return false; }
            }
            if (DateTime.TryParseExact(s, new[] { "M/d/yyyy", "MM/dd/yyyy", "yyyyMMdd", "yyyy-MM-dd" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return true;
            return ParseDate(s, out t);
        }

        static Dictionary<string, string> LoadSeen()
        {
            var d = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(SeenPath))
                    if (k != null)
                        foreach (var n in k.GetValueNames()) { var v = k.GetValue(n) as string; if (v != null) d[n] = v; }
            }
            catch { }
            return d;
        }

        static void SaveSeen(Dictionary<string, string> added)
        {
            if (added.Count == 0) return;
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(SeenPath))
                    foreach (var kv in added) k.SetValue(kv.Key, kv.Value, RegistryValueKind.String);
            }
            catch { }
        }
    }
}
