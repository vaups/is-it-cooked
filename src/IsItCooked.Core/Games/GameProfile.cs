// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace IsItCooked
{
    /// <summary>
    /// One game the Games page knows: where Steam puts it, its exe and the folder for the player's own config. Counter-Strike 2
    /// is the first; another game is another profile in <see cref="Games"/>.
    /// Anti-cheat safety: the app never opens, reads or touches a game's process or memory, and never changes a game file
    /// other than the player's own config (autoexec).
    /// </summary>
    public sealed class GameProfile
    {
        /// <summary>Short id, such as "cs2".</summary>
        public string Id;
        public string Name;
        /// <summary>The name people use, such as "CS2": "3 CS2 crashes".</summary>
        public string ShortName;
        public int SteamAppId;
        /// <summary>The exe as Windows' crash logs name it, such as "cs2.exe".</summary>
        public string ExeName;
        /// <summary>The exe's folder, inside the game's folder.</summary>
        public string ExeFolder;
        /// <summary>The player's own config files, inside the game's folder.</summary>
        public string ConfigFolder;

        public string ProcessName { get { return Path.GetFileNameWithoutExtension(ExeName); } }

        /// <summary>
        /// Whether the game is running. Looks for the process by name in Windows' process list only: the process itself is
        /// never opened.
        /// </summary>
        public bool IsRunning()
        {
            Process[] found = null;
            try { found = Process.GetProcessesByName(ProcessName); return found.Length > 0; }
            catch { return false; }
            finally { if (found != null) foreach (var p in found) p.Dispose(); }
        }

        /// <summary>Where Steam installed the game, or null when Steam or the game isn't there.</summary>
        public GameInstall Find()
        {
            string root = Steam.Root();
            var app = root == null ? null : Steam.FindApp(root, SteamAppId);
            return app == null ? null : new GameInstall(this, root, app);
        }
    }

    /// <summary>A game that is installed: its profile and folders.</summary>
    public sealed class GameInstall
    {
        public GameInstall(GameProfile profile, string steamRoot, SteamApp app) { Profile = profile; SteamRoot = steamRoot; App = app; }

        public GameProfile Profile { get; }
        public string SteamRoot { get; }
        public SteamApp App { get; }
        public string Folder { get { return App.Folder; } }
        /// <summary>The player's config folder (for CS2: game\csgo\cfg). The only place the app may write, and only on a click.</summary>
        public string ConfigFolder { get { return Path.Combine(Folder, Profile.ConfigFolder); } }
        public string ExePath { get { return Path.Combine(Folder, Profile.ExeFolder, Profile.ExeName); } }
    }

    /// <summary>The games the app knows.</summary>
    public static class Games
    {
        public static readonly GameProfile Cs2 = new GameProfile
        {
            Id = "cs2",
            Name = "Counter-Strike 2",
            ShortName = "CS2",
            SteamAppId = 730,
            ExeName = "cs2.exe",
            ExeFolder = @"game\bin\win64",
            ConfigFolder = @"game\csgo\cfg",
        };

        public static readonly IReadOnlyList<GameProfile> All = new[] { Cs2 };
    }
}
