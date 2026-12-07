// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    /// <summary>
    /// The autoexec builder: reading a player's file, the new text, backups, save and restore. Every file here is in a fake
    /// Steam folder (<see cref="FakeSteam"/>); the real game folder is never touched.
    /// </summary>
    [TestClass]
    public class AutoexecTests
    {
        static readonly DateTime T1 = new DateTime(2026, 12, 7, 15, 30, 0);
        static readonly DateTime T2 = new DateTime(2026, 12, 7, 15, 31, 5);
        static readonly DateTime T3 = new DateTime(2026, 12, 8, 9, 0, 0);

        static AutoexecSetting S(string command) { return Autoexec.Cs2.Single(s => s.Command == command); }

        /// <summary>The form as the tab fills it: each setting's current value in the file, or blank.</summary>
        static Dictionary<string, string> FormFrom(string text)
        {
            var file = AutoexecText.Parse(text);
            return Autoexec.Cs2.ToDictionary(s => s.Command, s => file.Value(s.Command) ?? "");
        }

        static AutoexecPlan Plan(string text, Dictionary<string, string> form)
        {
            return Autoexec.Plan(text, Autoexec.Cs2, s => form[s.Command]);
        }

        const string Player =
            "// my config\n" +
            "bind \"q\" \"+qsw\"\n" +
            "FPS_MAX \"0\"   // unlimited\n" +
            "sensitivity 1.05\n" +
            "// sensitivity 9\n" +
            "\tfps_max 240\n" +
            "volume 0.5; cl_showfps 1\n" +
            "alias x \"fps_max 30\"\n" +
            "echo done";

        [TestMethod]
        public void ReadsValuesTheWayTheGameDoes()
        {
            var file = AutoexecText.Parse(Player);
            Assert.AreEqual("240", file.Value("fps_max"));            // the last line wins; any case
            Assert.AreEqual("1.05", file.Value("sensitivity"));       // a commented-out line doesn't count
            Assert.IsNull(file.Value("volume"));                      // a line with two commands isn't managed
            Assert.IsNull(file.Value("zoom_sensitivity_ratio"));
            Assert.IsNull(file.Value("x"));                           // nor are aliases and binds
            Assert.AreEqual(Player, file.ToString());
            Assert.AreEqual("", AutoexecText.Parse(null).ToString());
        }

        [TestMethod]
        public void AnUnchangedFormLeavesTheFileAlone()
        {
            foreach (var text in new[] { Player, Player.Replace("\n", "\r\n") + "\r\n", "", "fps_max \"1.0e2\"\n" + "volume 0.500\n" })
            {
                var plan = Plan(text, FormFrom(text));
                Assert.AreEqual(text, plan.Text);
                Assert.AreEqual(0, plan.Changes);
            }
        }

        [TestMethod]
        public void ChangesKeepEveryOtherLineCommentsAndQuotes()
        {
            string text = "// mine\r\nfps_max \"0\" // no limit\r\nbind \"q\" \"+qsw\"\r\nfps_max 240\r\nvolume 0.5\r\nsensitivity 2 // old\r\necho bye";
            var form = FormFrom(text);
            form["fps_max"] = "144";
            form["zoom_sensitivity_ratio"] = "0,8";
            form["volume"] = "";
            form["cl_hud_telemetry_frametime_show"] = "2";
            var plan = Plan(text, form);
            Assert.AreEqual(0, plan.Invalid.Count);
            Assert.AreEqual(
                "// mine\r\nfps_max \"144\" // no limit\r\nbind \"q\" \"+qsw\"\r\nfps_max 144\r\nsensitivity 2 // old\r\necho bye\r\n" +
                "cl_hud_telemetry_frametime_show 2\r\nzoom_sensitivity_ratio 0.8\r\n", plan.Text);
            Assert.AreEqual(5, plan.Changes);   // 2 fps_max lines, volume removed, 2 lines added
        }

        [TestMethod]
        public void NewFileHasOneLinePerSetting()
        {
            var form = Autoexec.Cs2.ToDictionary(s => s.Command, s => "");
            form["volume"] = "0.25";
            form["fps_max"] = "240";
            form["mm_dedicated_search_maxping"] = " 80 ";
            var plan = Plan("", form);
            Assert.AreEqual("fps_max 240\r\nmm_dedicated_search_maxping 80\r\nvolume 0.25\r\n", plan.Text);
            Assert.AreEqual(3, plan.Changes);
            Assert.AreEqual("echo hi\nvolume 0.25\n", Plan("echo hi\n", new Dictionary<string, string>(form) { ["fps_max"] = "", ["mm_dedicated_search_maxping"] = "" }).Text);
        }

        [TestMethod]
        public void BadValuesAreRejected()
        {
            var fps = S("fps_max");
            foreach (var bad in new[] { "abc", "-1", "1001", "29", "1", "144.5", "1e3", "NaN", "Infinity", "1,000.5", "0x10", "1 2", "\"\"" })
                Assert.IsNull(fps.Normalize(bad), bad);
            Assert.AreEqual("0", fps.Normalize("0"));
            Assert.AreEqual("0", fps.Normalize("-0"));
            Assert.AreEqual("240", fps.Normalize(" \"240\" "));
            Assert.AreEqual("30", fps.Normalize("30"));
            Assert.AreEqual("1000", fps.Normalize("+1000"));
            Assert.AreEqual("0 or 30-1000", fps.Range);

            var sens = S("sensitivity");
            Assert.IsNull(sens.Normalize("0"));
            Assert.IsNull(sens.Normalize("8.1"));
            Assert.AreEqual("1.25", sens.Normalize("1,25"));
            Assert.AreEqual("2.5", sens.Normalize("2.50"));
            Assert.AreEqual("0.818933", S("zoom_sensitivity_ratio").Normalize("0.818933027098955175"));
            Assert.AreEqual("0.0001-8", sens.Range);

            var ping = S("mm_dedicated_search_maxping");
            Assert.IsNull(ping.Normalize("24"));
            Assert.IsNull(ping.Normalize("351"));
            Assert.AreEqual("350", ping.Normalize("350"));
            Assert.IsNull(S("volume").Normalize("1.5"));

            var counter = S("cl_hud_telemetry_frametime_show");
            Assert.AreEqual("2", counter.Normalize("2.0"));
            Assert.IsNull(counter.Normalize("3"));
            Assert.IsNull(counter.Normalize("Always"));
            Assert.IsNull(counter.Range);

            // A rejected value is reported, and its line stays as the file has it.
            var form = FormFrom("fps_max 240\n");
            form["fps_max"] = "lots";
            form["volume"] = "0.3";
            var plan = Plan("fps_max 240\n", form);
            CollectionAssert.AreEqual(new[] { "fps_max" }, plan.Invalid.Select(s => s.Command).ToArray());
            Assert.AreEqual("fps_max 240\nvolume 0.3\n", plan.Text);
        }

        [TestMethod]
        public void TheCatalogIsShortAndComplete()
        {
            Assert.IsTrue(Autoexec.Cs2.Count >= 5 && Autoexec.Cs2.Count <= 8);
            Assert.AreEqual(Autoexec.Cs2.Count, Autoexec.Cs2.Select(s => s.Command.ToLowerInvariant()).Distinct().Count());
            foreach (var s in Autoexec.Cs2)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(s.Label), s.Command);
                Assert.IsFalse(string.IsNullOrWhiteSpace(s.Why), s.Command);
                if (s.Kind == AutoexecKind.Number) Assert.IsTrue(s.Min < s.Max, s.Command);
                else Assert.IsTrue(s.Choices.Count >= 2, s.Command);
            }
        }

        [TestMethod]
        public void BackupNamesSortNewestFirst()
        {
            Assert.AreEqual("autoexec.cfg.20261207-153000.bak", Autoexec.BackupName(T1));
            Assert.AreEqual("autoexec.cfg.20261207-153000-2.bak", Autoexec.BackupName(T1, 2));
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                foreach (var name in new[] { Autoexec.BackupName(T1), Autoexec.BackupName(T3), Autoexec.BackupName(T1, 2), Autoexec.BackupName(T2),
                                             "autoexec.cfg.bak", "autoexec.cfg.2026-12-07.bak", "autoexec.cfg.20261207-153000.bak.txt",
                                             "config.cfg.20261207-153000.bak", "autoexec.cfg.20261399-153000.bak" })
                    File.WriteAllText(Path.Combine(folder, name), name);
                CollectionAssert.AreEqual(
                    new[] { Autoexec.BackupName(T3), Autoexec.BackupName(T2), Autoexec.BackupName(T1, 2), Autoexec.BackupName(T1) },
                    Autoexec.Backups(folder).Select(b => b.Name).ToArray());
                Assert.AreEqual(T3, Autoexec.Backups(folder)[0].Time);
                Assert.AreEqual(Autoexec.BackupName(T1, 3), Autoexec.NextBackupName(folder, T1));
                Assert.AreEqual(Autoexec.BackupName(T3.AddSeconds(1)), Autoexec.NextBackupName(folder, T3.AddSeconds(1)));
            }
        }

        [TestMethod]
        public void SaveBacksUpFirstAndNeverOverwritesABackup()
        {
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                string path = Autoexec.PathIn(folder);

                // No file yet: nothing to back up.
                var read = Autoexec.Read(folder);
                Assert.IsFalse(read.Exists);
                Assert.IsNull(read.Error);
                var r = Autoexec.Save(folder, read.Text, "fps_max 400\n", T1);
                Assert.IsTrue(r.Ok, r.Error);
                Assert.IsNull(r.Backup);
                Assert.AreEqual("fps_max 400\n", File.ReadAllText(path));

                // Then a change: the old file goes to a backup first.
                read = Autoexec.Read(folder);
                r = Autoexec.Save(folder, read.Text, "fps_max 144\n", T1);
                Assert.IsTrue(r.Ok, r.Error);
                Assert.AreEqual(Autoexec.BackupName(T1), r.Backup);
                Assert.AreEqual("fps_max 400\n", File.ReadAllText(Path.Combine(folder, r.Backup)));
                Assert.AreEqual("fps_max 144\n", File.ReadAllText(path));

                // Another save in the same second gets the next name; the first backup is kept as it was.
                r = Autoexec.Save(folder, Autoexec.Read(folder).Text, "fps_max 240\n", T1);
                Assert.AreEqual(Autoexec.BackupName(T1, 2), r.Backup);
                Assert.AreEqual("fps_max 400\n", File.ReadAllText(Path.Combine(folder, Autoexec.BackupName(T1))));
                Assert.AreEqual("fps_max 144\n", File.ReadAllText(Path.Combine(folder, Autoexec.BackupName(T1, 2))));

                // Nothing else is left in the folder (no temporary files).
                CollectionAssert.AreEquivalent(new[] { "autoexec.cfg", Autoexec.BackupName(T1), Autoexec.BackupName(T1, 2) },
                                               Directory.GetFiles(folder).Select(Path.GetFileName).ToArray());
            }
        }

        [TestMethod]
        public void ARestoreCanBeUndone()
        {
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                string path = Autoexec.PathIn(folder);
                var original = new byte[] { 0xEF, 0xBB, 0xBF, (byte)'f', (byte)'p', (byte)'s', (byte)'_', (byte)'m', (byte)'a', (byte)'x', (byte)' ', (byte)'0', (byte)'\n' };
                File.WriteAllBytes(path, original);

                var saved = Autoexec.Save(folder, Autoexec.Read(folder).Text, "fps_max 144\n", T1);
                Assert.IsTrue(saved.Ok, saved.Error);

                var restored = Autoexec.Restore(folder, saved.Backup, T2);
                Assert.IsTrue(restored.Ok, restored.Error);
                CollectionAssert.AreEqual(original, File.ReadAllBytes(path));                 // byte for byte, BOM included
                Assert.AreEqual(Autoexec.BackupName(T2), restored.Backup);
                Assert.AreEqual("fps_max 144\n", File.ReadAllText(Path.Combine(folder, restored.Backup)));

                var undone = Autoexec.Restore(folder, restored.Backup, T3);
                Assert.IsTrue(undone.Ok, undone.Error);
                Assert.AreEqual("fps_max 144\n", File.ReadAllText(path));
                CollectionAssert.AreEqual(new[] { Autoexec.BackupName(T3), Autoexec.BackupName(T2), Autoexec.BackupName(T1) },
                                          Autoexec.Backups(folder).Select(b => b.Name).ToArray());
                CollectionAssert.AreEqual(original, File.ReadAllBytes(Path.Combine(folder, Autoexec.BackupName(T3))));
            }
        }

        [TestMethod]
        public void RestoreOnlyTakesTheAppsBackups()
        {
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                File.WriteAllText(Autoexec.PathIn(folder), "fps_max 0\n");
                File.WriteAllText(Path.Combine(steam.Base, Autoexec.BackupName(T1)), "outside");
                foreach (var bad in new[] { null, "", "autoexec.cfg", Autoexec.BackupName(T2), @"..\..\" + Autoexec.BackupName(T1),
                                            Path.Combine(steam.Base, Autoexec.BackupName(T1)), "config.cfg" })
                    Assert.AreEqual("Backup not found", Autoexec.Restore(folder, bad, T3).Error, bad ?? "null");
                Assert.AreEqual("fps_max 0\n", File.ReadAllText(Autoexec.PathIn(folder)));
                Assert.AreEqual(0, Autoexec.Backups(folder).Count);
            }
        }

        [TestMethod]
        public void AReadOnlyFileIsLeftAlone()
        {
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                string path = Autoexec.PathIn(folder);
                File.WriteAllText(Path.Combine(folder, Autoexec.BackupName(T1)), "fps_max 30\n");
                File.WriteAllText(path, "fps_max 0\n");
                File.SetAttributes(path, FileAttributes.ReadOnly);
                try
                {
                    Assert.AreEqual("Read-only file", Autoexec.Save(folder, "fps_max 0\n", "fps_max 144\n", T2).Error);
                    Assert.AreEqual("Read-only file", Autoexec.Restore(folder, Autoexec.BackupName(T1), T2).Error);
                    Assert.AreEqual("fps_max 0\n", File.ReadAllText(path));
                    Assert.AreEqual(1, Autoexec.Backups(folder).Count);   // no backup made for a write that can't happen
                    Assert.AreEqual(2, Directory.GetFiles(folder).Length);
                }
                finally { File.SetAttributes(path, FileAttributes.Normal); }
            }
        }

        [TestMethod]
        public void AMissingFolderIsAShortMessage()
        {
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                Directory.Delete(folder);
                foreach (var f in new[] { folder, null, "" })
                {
                    Assert.AreEqual("Folder not found", Autoexec.Read(f).Error);
                    Assert.AreEqual("Folder not found", Autoexec.Save(f, "", "fps_max 144\n", T1).Error);
                    Assert.AreEqual("Folder not found", Autoexec.Restore(f, Autoexec.BackupName(T1), T1).Error);
                    Assert.AreEqual(0, Autoexec.Backups(f).Count);
                }
                Assert.IsFalse(Directory.Exists(folder));   // never created
            }
        }

        [TestMethod]
        public void AnEditMadeElsewhereIsNeverLost()
        {
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                string path = Autoexec.PathIn(folder);
                File.WriteAllText(path, "fps_max 0\n");
                var read = Autoexec.Read(folder);
                File.WriteAllText(path, "fps_max 0\nbind x y\n");   // edited in Notepad meanwhile
                Assert.AreEqual("Changed outside the app", Autoexec.Save(folder, read.Text, "fps_max 144\n", T1).Error);
                Assert.AreEqual("fps_max 0\nbind x y\n", File.ReadAllText(path));
                Assert.AreEqual(0, Autoexec.Backups(folder).Count);
            }
        }

        [TestMethod]
        public void OtherBytesInTheFileAreKept()
        {
            using (var steam = new FakeSteam())
            {
                string folder = Games.Cs2.Find().ConfigFolder;
                string path = Autoexec.PathIn(folder);

                // UTF-8 with a BOM and a non-English echo line.
                var utf8 = new UTF8Encoding(true);
                File.WriteAllText(path, "echo \"Grüße · ✓\"\r\nfps_max 0\r\n", utf8);
                var read = Autoexec.Read(folder);
                var plan = Autoexec.Plan(read.Text, new[] { S("fps_max") }, s => "144");
                Assert.IsTrue(Autoexec.Save(folder, read.Text, plan.Text, T1).Ok);
                var bytes = File.ReadAllBytes(path);
                CollectionAssert.AreEqual(utf8.GetPreamble().Concat(utf8.GetBytes("echo \"Grüße · ✓\"\r\nfps_max 144\r\n")).ToArray(), bytes);

                // An old file in the Windows code page (not valid UTF-8): its bytes stay as they were.
                if (!Encoding.Default.IsSingleByte) Assert.Inconclusive("Needs a single-byte Windows code page.");
                var ansi = new byte[] { (byte)'e', (byte)'c', (byte)'h', (byte)'o', (byte)' ', 0xE9, (byte)'\n', (byte)'f', (byte)'p', (byte)'s', (byte)'_', (byte)'m', (byte)'a', (byte)'x', (byte)' ', (byte)'0', (byte)'\n' };
                File.WriteAllBytes(path, ansi);
                read = Autoexec.Read(folder);
                plan = Autoexec.Plan(read.Text, new[] { S("fps_max") }, s => "60");
                Assert.IsTrue(Autoexec.Save(folder, read.Text, plan.Text, T2).Ok);
                CollectionAssert.AreEqual(ansi.Take(15).Concat(new[] { (byte)'6', (byte)'0', (byte)'\n' }).ToArray(), File.ReadAllBytes(path));
            }
        }
    }
}
