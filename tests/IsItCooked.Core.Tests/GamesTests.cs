// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>
    /// Finding Steam and the games in it, with a fake Steam folder (ISITCOOKED_STEAM_ROOT): the real one is never read here.
    /// <see cref="FakeSteam"/> is shared with the other game tests.
    /// </summary>
    [TestClass]
    public class GamesTests
    {
        [TestMethod]
        public void VdfReadsLibraryFolders()
        {
            var v = Vdf.Parse("\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"C:\\\\Program Files (x86)\\\\Steam\"\n\t\t\"apps\"\n\t\t{\n\t\t\t\"730\"\t\t\"123\"\n\t\t}\n\t}\n" +
                              "\t\"1\"\n\t{\n\t\t\"path\"\t\t\"F:\\\\SteamLibrary\" // a comment\n\t}\n}\n");
            var folders = v.Block("LibraryFolders");   // keys match without regard to case
            Assert.IsNotNull(folders);
            CollectionAssert.AreEqual(new[] { "0", "1" }, folders.Blocks.Select(b => b.Key).ToArray());
            Assert.AreEqual(@"C:\Program Files (x86)\Steam", folders.Block("0")["path"]);
            Assert.AreEqual(@"F:\SteamLibrary", folders.Block("1")["path"]);
            Assert.AreEqual("123", folders.Block("0").Block("apps")["730"]);
            Assert.IsNull(folders.Block("0")["missing"]);
        }

        [TestMethod]
        public void VdfSurvivesBrokenFiles()
        {
            foreach (var text in new[] { "", "{", "}", "\"a\"", "\"a\" {", "\"a\" { \"b\" ", "\"a\" \"unterminated", "[$WIN32] \"a\" \"1\"" })
                Assert.IsNotNull(Vdf.Parse(text), text);
            Assert.AreEqual("1", Vdf.Parse("\"a\" \"1\" [$WIN32]")["a"]);
            Assert.IsNull(Vdf.Load(@"Z:\no\such\file.vdf"));
        }

        [TestMethod]
        public void FindsTheGameInASecondLibrary()
        {
            using (var steam = new FakeSteam(secondLibrary: true))
            {
                var game = Games.Cs2.Find();
                Assert.IsNotNull(game);
                Assert.AreEqual(steam.Library2, game.App.Library);
                Assert.AreEqual(Path.Combine(steam.Library2, @"steamapps\common\Counter-Strike Global Offensive"), game.Folder);
                Assert.AreEqual(Path.Combine(game.Folder, @"game\csgo\cfg"), game.ConfigFolder);
                Assert.AreEqual(Path.Combine(game.Folder, @"game\bin\win64\cs2.exe"), game.ExePath);
                Assert.AreEqual("Counter-Strike 2", game.App.Name);
                Assert.AreEqual(new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc).ToLocalTime(), game.App.LastPlayed);
                CollectionAssert.AreEqual(new[] { steam.Root, steam.Library2 }, Steam.Libraries(steam.Root));
            }
        }

        [TestMethod]
        public void FindsTheGameInSteamsOwnFolder()
        {
            using (var steam = new FakeSteam(secondLibrary: false))
                Assert.AreEqual(steam.Root, Games.Cs2.Find().App.Library);
        }

        [TestMethod]
        public void NoSteamMeansNoGame()
        {
            string old = Environment.GetEnvironmentVariable(Steam.RootVariable);
            try
            {
                Environment.SetEnvironmentVariable(Steam.RootVariable, Path.Combine(Path.GetTempPath(), "iic-no-steam-" + Guid.NewGuid().ToString("N")));
                Assert.IsNull(Steam.Root());
                Assert.IsNull(Games.Cs2.Find());
                Assert.AreEqual(0, Steam.Libraries(null).Count);
            }
            finally { Environment.SetEnvironmentVariable(Steam.RootVariable, old); }
        }

        [TestMethod]
        public void AManifestWithoutTheGameFolderIsNotAnInstall()
        {
            using (var steam = new FakeSteam(secondLibrary: false))
            {
                Directory.Delete(Games.Cs2.Find().Folder, true);
                Assert.IsNull(Games.Cs2.Find());
            }
        }

        [TestMethod]
        public void OlderSteamLibraryListsWork()
        {
            using (var steam = new FakeSteam(secondLibrary: true))
            {
                File.WriteAllText(Path.Combine(steam.Root, @"steamapps\libraryfolders.vdf"),
                    "\"LibraryFolders\"\n{\n\t\"TimeNextStatsReport\"\t\"1\"\n\t\"1\"\t\"" + steam.Library2.Replace(@"\", @"\\") + "\"\n}\n");
                CollectionAssert.AreEqual(new[] { steam.Root, steam.Library2 }, Steam.Libraries(steam.Root));
            }
        }

        [TestMethod]
        public void IsRunningOnlyLooksAtTheProcessList()
        {
            var none = new GameProfile { Id = "x", Name = "X", ExeName = "iic-no-such-game-" + Guid.NewGuid().ToString("N") + ".exe" };
            Assert.IsFalse(none.IsRunning());
        }

        [TestMethod]
        public void GamePageIds()
        {
            Assert.AreEqual("games/crashes", PageIds.Parse("games"));
            Assert.AreEqual("games/autoexec", PageIds.Parse("GAMES/Autoexec"));
            Assert.AreEqual("games/checklist", PageIds.Parse("games/checklist"));
            Assert.AreEqual("about", PageIds.Parse("11"));   // the 1.x numbers don't move
            Assert.AreEqual(PageIds.Games, PageIds.Section("games/autoexec"));
            Assert.AreEqual("autoexec", PageIds.Tab("games/autoexec"));
        }

        [TestMethod]
        public void ButtonsOpenOnlyWebPagesSteamsFileCheckAndWindowsSettings()
        {
            Assert.IsTrue(LinkTable.CanOpen("https://www.memtest.org/"));
            Assert.IsTrue(LinkTable.CanOpen(LinkTable.SteamValidate(730)));
            Assert.AreEqual("steam://validate/730", LinkTable.SteamValidate(Games.Cs2.SteamAppId));
            Assert.IsTrue(LinkTable.CanOpen("ms-settings:gaming-gamemode"));
            foreach (var bad in new[] { null, "", "http://example.com", "steam://run/730", "steam://validate/730 -x", "file:///C:/Windows/notepad.exe",
                                        "ms-settings:x&y", "C:\\Windows\\notepad.exe", "steam://validate/" })
                Assert.IsFalse(LinkTable.CanOpen(bad), bad ?? "null");
        }
    }

    /// <summary>
    /// A throwaway Steam folder under %TEMP% with Counter-Strike 2 installed (and its cfg folder), set as ISITCOOKED_STEAM_ROOT
    /// until disposed. With <c>secondLibrary</c> the game sits in another library folder, as on PCs with a games drive.
    /// </summary>
    public sealed class FakeSteam : IDisposable
    {
        readonly string old;
        public string Root { get; }
        public string Library2 { get; }
        public string Base { get; }

        public FakeSteam(bool secondLibrary = false)
        {
            old = Environment.GetEnvironmentVariable(Steam.RootVariable);
            Base = Path.Combine(Path.GetTempPath(), "iic-steam-" + Guid.NewGuid().ToString("N"));
            Root = Path.Combine(Base, "Steam");
            Library2 = Path.Combine(Base, "SteamLibrary");
            Directory.CreateDirectory(Path.Combine(Root, "steamapps"));
            Directory.CreateDirectory(Path.Combine(Library2, "steamapps"));
            File.WriteAllText(Path.Combine(Root, @"steamapps\libraryfolders.vdf"),
                "\"libraryfolders\"\n{\n\t\"0\"\n\t{\n\t\t\"path\"\t\t\"" + Root.Replace(@"\", @"\\") + "\"\n\t}\n" +
                "\t\"1\"\n\t{\n\t\t\"path\"\t\t\"" + Library2.Replace(@"\", @"\\") + "\"\n\t}\n}\n");
            string lib = secondLibrary ? Library2 : Root;
            File.WriteAllText(Path.Combine(lib, @"steamapps\appmanifest_730.acf"),
                "\"AppState\"\n{\n\t\"appid\"\t\t\"730\"\n\t\"name\"\t\t\"Counter-Strike 2\"\n\t\"installdir\"\t\t\"Counter-Strike Global Offensive\"\n" +
                "\t\"LastPlayed\"\t\t\"1796126400\"\n}\n");
            Directory.CreateDirectory(Path.Combine(lib, @"steamapps\common\Counter-Strike Global Offensive\game\csgo\cfg"));
            Directory.CreateDirectory(Path.Combine(lib, @"steamapps\common\Counter-Strike Global Offensive\game\bin\win64"));
            Environment.SetEnvironmentVariable(Steam.RootVariable, Root);
        }

        public void Dispose()
        {
            Environment.SetEnvironmentVariable(Steam.RootVariable, old);
            try { Directory.Delete(Base, true); } catch { }
        }
    }
}
