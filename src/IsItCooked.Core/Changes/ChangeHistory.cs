// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace IsItCooked
{
    /// <summary>A driver Windows installed for a device, from its setup log.</summary>
    public sealed class DriverInstall
    {
        public DateTime Time;
        public string DeviceId = "";
        public string Version = "";
    }

    /// <summary>
    /// Reads Windows' device setup logs (C:\Windows\INF\setupapi.dev*.log). Each device install there is a section that
    /// starts with "&gt;&gt;&gt;  [Device Install ... - &lt;device id&gt;]", has a start time, the driver's class and version,
    /// and ends with an exit status. Only graphics cards (display class, PCI devices) are kept.
    /// </summary>
    public static class SetupApiLog
    {
        const string DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}";

        public static List<DriverInstall> GraphicsInstalls(IEnumerable<string> lines)
        {
            var found = new List<DriverInstall>();
            string device = null, version = null;
            DateTime? start = null;
            bool display = false;
            foreach (var raw in lines ?? Enumerable.Empty<string>())
            {
                string line = raw ?? "";
                if (line.StartsWith(">>>  [Device Install", StringComparison.Ordinal))
                {
                    int dash = line.LastIndexOf(" - ", StringComparison.Ordinal), end = line.LastIndexOf(']');
                    string id = dash > 0 && end > dash ? line.Substring(dash + 3, end - dash - 3).Trim() : "";
                    device = id.StartsWith(@"PCI\VEN_", StringComparison.OrdinalIgnoreCase) ? id : null;
                    version = null; start = null; display = false;
                    continue;
                }
                if (device == null) continue;
                if (line.StartsWith(">>>  Section start ", StringComparison.Ordinal))
                {
                    DateTime t;
                    if (DateTime.TryParseExact(line.Substring(19).Trim(), "yyyy/MM/dd HH:mm:ss.fff", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) start = t;
                }
                else if (line.IndexOf("Class GUID", StringComparison.Ordinal) >= 0)
                    display = line.IndexOf(DisplayClass, StringComparison.OrdinalIgnoreCase) >= 0;
                else if (version == null && display && line.IndexOf("Driver Version", StringComparison.Ordinal) >= 0)
                {
                    // "inf:      Driver Version: 11/28/2026,32.0.16.2147" or "Driver Version = ..."
                    int comma = line.LastIndexOf(',');
                    if (comma > 0) version = line.Substring(comma + 1).Trim();
                }
                else if (line.StartsWith("<<<  [Exit status: ", StringComparison.Ordinal))
                {
                    if (line.IndexOf("SUCCESS", StringComparison.Ordinal) >= 0 && start.HasValue && !string.IsNullOrEmpty(version) && !GpuDrivers.IsInbox(version))
                        found.Add(new DriverInstall { Time = start.Value, DeviceId = device, Version = version });
                    device = null;
                }
            }
            return found;
        }

        /// <summary>The installs where a device's driver version changed, oldest first (reinstalls of the same version drop out).</summary>
        public static List<DriverInstall> VersionChanges(IEnumerable<DriverInstall> installs)
        {
            var result = new List<DriverInstall>();
            foreach (var device in (installs ?? Enumerable.Empty<DriverInstall>()).GroupBy(i => i.DeviceId, StringComparer.OrdinalIgnoreCase))
            {
                string last = null;
                foreach (var i in device.OrderBy(x => x.Time))
                {
                    if (i.Version == last) continue;
                    result.Add(i);
                    last = i.Version;
                }
            }
            return result.OrderBy(i => i.Time).ToList();
        }
    }

    /// <summary>
    /// "First seen" notes: when Is It Cooked? first saw each driver and BIOS version. Stored as name "key|version",
    /// value "yyyy-MM-ddTHH:mm:ss" (HKCU\Software\IsItCooked\Seen). A version seen after an older one dates an update;
    /// the very first version the app saw doesn't, since it was already there.
    /// </summary>
    public static class FirstSeen
    {
        /// <summary>Adds "key|version" with <paramref name="now"/> unless it is already there. True when it was added.</summary>
        public static bool Record(IDictionary<string, string> store, string key, string version, DateTime now)
        {
            if (store == null || string.IsNullOrEmpty(key) || string.IsNullOrEmpty(version)) return false;
            string name = key + "|" + version.Trim();
            if (store.ContainsKey(name)) return false;
            store[name] = now.ToString("s", CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>The versions of <paramref name="key"/> in the order the app first saw them.</summary>
        public static List<KeyValuePair<string, DateTime>> History(IDictionary<string, string> store, string key)
        {
            var list = new List<KeyValuePair<string, DateTime>>();
            if (store == null) return list;
            string prefix = key + "|";
            foreach (var kv in store)
            {
                DateTime t;
                if (kv.Key.StartsWith(prefix, StringComparison.Ordinal) &&
                    DateTime.TryParseExact(kv.Value, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out t))
                    list.Add(new KeyValuePair<string, DateTime>(kv.Key.Substring(prefix.Length), t));
            }
            return list.OrderBy(kv => kv.Value).ToList();
        }
    }

    /// <summary>What the scan read about one graphics card.</summary>
    public sealed class GpuState
    {
        public string Name = "";
        public string PnpId = "";
        public string Version = "";
        /// <summary>When its driver package was added to Windows (the .inf file's creation time), if known.</summary>
        public DateTime? InfTime;
    }

    /// <summary>What the scan read about Windows' own history.</summary>
    public sealed class WindowsState
    {
        /// <summary>When Windows was last upgraded to a new version or reinstalled (InstallDate in the registry).</summary>
        public DateTime? InstallDate;
        /// <summary>"Windows 11 Pro 26H2 (build 26300.9974)".</summary>
        public string Now = "";
        /// <summary>Older Windows versions and when they were upgraded (HKLM\SYSTEM\Setup\Source OS keys).</summary>
        public List<KeyValuePair<DateTime, string>> Upgrades = new List<KeyValuePair<DateTime, string>>();
        /// <summary>Installed updates: the day and the KB number.</summary>
        public List<KeyValuePair<DateTime, string>> Updates = new List<KeyValuePair<DateTime, string>>();
    }

    /// <summary>Turns what the scan read into dated changes. No I/O here: ChangeScanner reads the PC.</summary>
    public static class ChangeHistory
    {
        /// <summary>
        /// Driver installs for one graphics card: from the setup logs, then the driver in use now (dated by its .inf file if
        /// the logs don't reach back that far), then versions the app noticed itself.
        /// </summary>
        public static List<SystemChange> Gpu(GpuState gpu, IEnumerable<DriverInstall> logInstalls, IDictionary<string, string> seen)
        {
            var list = new List<SystemChange>();
            string key = GpuDrivers.Key(gpu.PnpId);
            if (key == null || string.IsNullOrEmpty(gpu.Version) || GpuDrivers.IsInbox(gpu.Version)) return list;
            string vendor = GpuDrivers.Vendor(gpu.PnpId);
            Func<string, DateTime, bool, SystemChange> make = (version, time, approx) => new SystemChange
            {
                Time = time, Kind = ChangeKind.GpuDriver, Key = key, Name = GpuDrivers.Name(vendor, version), Approximate = approx,
                Detail = gpu.Name + ": driver " + version + (GpuDrivers.FriendlyVersion(vendor, version) != version ? " (" + GpuDrivers.FriendlyVersion(vendor, version) + ")" : "") +
                         (approx ? ". Date: when Is It Cooked? first saw it." : ".")
            };

            var logged = SetupApiLog.VersionChanges((logInstalls ?? Enumerable.Empty<DriverInstall>()).Where(i => GpuDrivers.Key(i.DeviceId) == key));
            foreach (var i in logged) list.Add(make(i.Version, i.Time, false));

            var history = FirstSeen.History(seen, key);
            var last = list.LastOrDefault();
            if (last == null || last.Name != GpuDrivers.Name(vendor, gpu.Version))
            {
                // The logs don't show the install of the driver in use now: date it by its .inf file, or by when the app noticed it.
                int idx = history.FindIndex(kv => kv.Key == gpu.Version);
                if (gpu.InfTime.HasValue) list.Add(make(gpu.Version, gpu.InfTime.Value, false));
                else if (idx > 0) list.Add(make(gpu.Version, history[idx].Value, true));
            }
            // Versions the app noticed that the logs no longer have (never the first one it saw: it was already there).
            for (int i = 1; i < history.Count; i++)
            {
                string name = GpuDrivers.Name(vendor, history[i].Key);
                if (!list.Any(c => c.Name == name)) list.Add(make(history[i].Key, history[i].Value, true));
            }
            list = list.OrderBy(c => c.Time).ToList();
            var current = list.LastOrDefault(c => c.Name == GpuDrivers.Name(vendor, gpu.Version));
            if (current != null && current == list.Last()) current.Current = true;
            return list;
        }

        /// <summary>BIOS updates the app noticed: every version after the first one it saw. The newest is the one in use.</summary>
        public static List<SystemChange> Bios(IDictionary<string, string> seen, string currentVersion)
        {
            var history = FirstSeen.History(seen, SystemChange.BiosKey);
            var list = new List<SystemChange>();
            for (int i = 1; i < history.Count; i++)
                list.Add(new SystemChange
                {
                    Time = history[i].Value, Kind = ChangeKind.Bios, Key = SystemChange.BiosKey, Name = "BIOS " + history[i].Key, Approximate = true,
                    Detail = "BIOS version " + history[i].Key + " (before: " + history[i - 1].Key + "). Date: when Is It Cooked? first saw it; the update happened before that.",
                    Current = i == history.Count - 1 && history[i].Key == (currentVersion ?? "").Trim(),
                });
            return list;
        }

        /// <summary>Windows upgrades (new versions) and the monthly updates, one marker per day.</summary>
        public static List<SystemChange> Windows(WindowsState w)
        {
            var list = new List<SystemChange>();
            var older = w.Upgrades.OrderBy(u => u.Key).ToList();
            if (w.InstallDate.HasValue)
            {
                // Windows writes the old version's key just before the new one's install date: that's the same upgrade.
                var same = older.LastOrDefault(u => Math.Abs((w.InstallDate.Value - u.Key).TotalDays) <= 7);
                if (same.Value != null) older.Remove(same);
                list.Add(new SystemChange
                {
                    Time = w.InstallDate.Value, Kind = ChangeKind.WindowsUpgrade, Key = SystemChange.WindowsKey, Name = "Windows upgrade", Current = true,
                    Detail = "Windows was upgraded to a new version or reinstalled." + (same.Value != null ? " Before: " + same.Value + "." : "") +
                             (string.IsNullOrEmpty(w.Now) ? "" : " Now: " + w.Now + "."),
                });
            }
            foreach (var u in older)
                list.Add(new SystemChange
                {
                    Time = u.Key, Kind = ChangeKind.WindowsUpgrade, Key = SystemChange.WindowsKey, Name = "Windows upgrade",
                    Detail = "Windows was upgraded from " + u.Value + ".",
                });
            foreach (var day in w.Updates.Where(u => !string.IsNullOrEmpty(u.Value)).GroupBy(u => u.Key.Date))
            {
                var kbs = day.Select(u => u.Value.Trim()).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
                list.Add(new SystemChange
                {
                    Time = day.Key, Kind = ChangeKind.WindowsUpdate, Key = SystemChange.WindowsUpdateKey,
                    Name = kbs.Count == 1 ? "Windows update" : "Windows updates", Detail = string.Join(", ", kbs) + ".",
                });
            }
            return list.OrderBy(c => c.Time).ToList();
        }

        /// <summary>The "since" ranges to offer: the GPU driver(s), the last Windows upgrade and the BIOS update in use now.</summary>
        public static List<TimeRange> SinceOptions(IEnumerable<SystemChange> changes, DateTime now)
        {
            return (changes ?? Enumerable.Empty<SystemChange>())
                .Where(c => c.Current && c.Kind != ChangeKind.WindowsUpdate && c.Time <= now)
                .GroupBy(c => c.Key).Select(g => g.OrderByDescending(c => c.Time).First())
                .OrderBy(c => c.Kind).ThenByDescending(c => c.Time)
                .Select(c => TimeRange.SinceChange(c, now)).ToList();
        }
    }
}
