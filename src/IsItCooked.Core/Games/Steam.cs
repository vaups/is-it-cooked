// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace IsItCooked
{
    /// <summary>A game Steam has installed, from its appmanifest_&lt;id&gt;.acf.</summary>
    public sealed class SteamApp
    {
        public int AppId;
        public string Name;
        /// <summary>The game's folder: &lt;library&gt;\steamapps\common\&lt;installdir&gt;.</summary>
        public string Folder;
        /// <summary>The Steam library folder it is in.</summary>
        public string Library;
        /// <summary>When it was last played, if Steam knows.</summary>
        public DateTime? LastPlayed;
    }

    /// <summary>
    /// Finds Steam, its library folders and the games in them. Only reads: Steam's own files are never changed.
    /// </summary>
    public static class Steam
    {
        /// <summary>
        /// Test hook: a folder that stands in for Steam's (with steamapps\libraryfolders.vdf and appmanifest files), so tests
        /// never read or write the real one. When it is set the registry isn't read; when the folder doesn't exist, there is no Steam.
        /// </summary>
        public const string RootVariable = "ISITCOOKED_STEAM_ROOT";

        /// <summary>Steam's folder, or null when Steam isn't installed.</summary>
        public static string Root()
        {
            string fake = Environment.GetEnvironmentVariable(RootVariable);
            if (!string.IsNullOrEmpty(fake)) return Directory.Exists(fake) ? Path.GetFullPath(fake) : null;
            var candidates = new[]
            {
                Reg(Registry.CurrentUser, @"Software\Valve\Steam", "SteamPath"),
                Reg(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath"),
                Reg(Registry.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath"),
            };
            foreach (var c in candidates)
            {
                string p = Normalize(c);
                if (p != null && Directory.Exists(p)) return p;
            }
            return null;
        }

        /// <summary>Steam's own folder first, then the other library folders from steamapps\libraryfolders.vdf.</summary>
        public static List<string> Libraries(string root)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(root)) return list;
            list.Add(root);
            var vdf = Vdf.Load(Path.Combine(root, "steamapps", "libraryfolders.vdf")) ?? Vdf.Load(Path.Combine(root, "config", "libraryfolders.vdf"));
            var folders = vdf == null ? null : vdf.Block("libraryfolders");
            if (folders != null)
            {
                // Newer Steam: "0" { "path" "D:\\SteamLibrary" ... }. Older Steam: "1" "D:\\SteamLibrary".
                foreach (var b in folders.Blocks) list.Add(b.Value["path"]);
                foreach (var v in folders.Values) { int n; if (int.TryParse(v.Key, out n)) list.Add(v.Value); }
            }
            return list.Select(Normalize).Where(p => p != null && Directory.Exists(p))
                       .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The game with this Steam app id, if it is installed in one of the libraries; otherwise null.</summary>
        public static SteamApp FindApp(string root, int appId)
        {
            foreach (var lib in Libraries(root))
            {
                var acf = Vdf.Load(Path.Combine(lib, "steamapps", "appmanifest_" + appId.ToString(CultureInfo.InvariantCulture) + ".acf"));
                var state = acf == null ? null : acf.Block("AppState");
                string dir = state == null ? null : state["installdir"];
                if (string.IsNullOrEmpty(dir)) continue;
                string folder = Path.Combine(lib, "steamapps", "common", dir);
                if (!Directory.Exists(folder)) continue;
                long played;
                return new SteamApp
                {
                    AppId = appId,
                    Name = state["name"],
                    Folder = folder,
                    Library = lib,
                    LastPlayed = long.TryParse(state["LastPlayed"], NumberStyles.Integer, CultureInfo.InvariantCulture, out played) && played > 0
                        ? DateTimeOffset.FromUnixTimeSeconds(played).LocalDateTime : (DateTime?)null,
                };
            }
            return null;
        }

        static string Reg(RegistryKey hive, string path, string name)
        {
            try { using (var k = hive.OpenSubKey(path)) return k == null ? null : k.GetValue(name) as string; }
            catch { return null; }
        }

        /// <summary>"c:/program files (x86)/steam" (as Steam stores it) to a full Windows path; null if it isn't one.</summary>
        static string Normalize(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            try { return Path.GetFullPath(path.Trim().Replace('/', '\\')).TrimEnd('\\'); }
            catch { return null; }
        }
    }
}
