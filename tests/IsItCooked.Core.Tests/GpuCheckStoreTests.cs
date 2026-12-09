// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class GpuCheckStoreTests
    {
        static readonly DateTime Start = new DateTime(2026, 12, 20, 19, 2, 11);
        string root, folder, dataDir;

        // Every test runs in a scratch folder, with ISITCOOKED_DATA_DIR pointing there too, so nothing can reach the real
        // %LOCALAPPDATA%\IsItCooked. German settings write 96,5 for 96.5: the file must not.
        [TestInitialize]
        public void Init()
        {
            Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
            root = Path.Combine(Path.GetTempPath(), "IsItCooked.Tests", Guid.NewGuid().ToString("N"));
            folder = Path.Combine(root, "GpuChecks");
            dataDir = Environment.GetEnvironmentVariable(GpuCheckStore.DataDirVariable);
            Environment.SetEnvironmentVariable(GpuCheckStore.DataDirVariable, root);
        }

        [TestCleanup]
        public void Cleanup()
        {
            Environment.SetEnvironmentVariable(GpuCheckStore.DataDirVariable, dataDir);
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            try { Directory.Delete(root, true); } catch { }
        }

        static GpuCheckFile Check(DateTime start, int seconds = 10, string note = "", bool pinned = false)
        {
            var c = new GpuCheckFile
            {
                Info = new GpuCheckInfo
                {
                    App = "2.1.0", Start = start, End = start.AddSeconds(seconds), Gpu = "NVIDIA GeForce RTX 4080 SUPER", VendorId = 0x10DE, DeviceId = 0x2702,
                    Driver = "591.44", Bios = "F12", Game = "cs2.exe", Note = note, Pinned = pinned,
                }
            };
            for (int i = 0; i < seconds; i++)
                c.Samples.Add(new GpuSample
                {
                    Time = i, Load = 96.5, ClockMhz = 2610, MaxClockMhz = 3105, TempC = 74.25, HotSpotC = 86, PowerW = 310.4, PowerLimitW = 320,
                    VramUsedMb = 9318.5, VramTotalMb = 16376, PcieGen = 4, PcieLanes = 16, PcieMaxGen = 4, PcieMaxLanes = 16, CpuThread = 45.5, Flags = GpuLimits.PowerLimit,
                });
            return c;
        }

        static string Text(GpuCheckFile c)
        {
            var w = new StringWriter(CultureInfo.InvariantCulture);
            GpuCheckStore.Write(w, c);
            return w.ToString();
        }

        static GpuCheckFile Parse(params string[] lines) { return GpuCheckStore.Read(new StringReader(string.Join("\r\n", lines))); }

        static void AssertSame(GpuSample a, GpuSample b)
        {
            Assert.AreEqual(a.Time, b.Time);
            Assert.AreEqual(a.Load, b.Load);
            Assert.AreEqual(a.ClockMhz, b.ClockMhz);
            Assert.AreEqual(a.MaxClockMhz, b.MaxClockMhz);
            Assert.AreEqual(a.TempC, b.TempC);
            Assert.AreEqual(a.HotSpotC, b.HotSpotC);
            Assert.AreEqual(a.PowerW, b.PowerW);
            Assert.AreEqual(a.PowerLimitW, b.PowerLimitW);
            Assert.AreEqual(a.VramUsedMb, b.VramUsedMb);
            Assert.AreEqual(a.VramTotalMb, b.VramTotalMb);
            Assert.AreEqual(a.PcieGen, b.PcieGen);
            Assert.AreEqual(a.PcieLanes, b.PcieLanes);
            Assert.AreEqual(a.PcieMaxGen, b.PcieMaxGen);
            Assert.AreEqual(a.PcieMaxLanes, b.PcieMaxLanes);
            Assert.AreEqual(a.CpuThread, b.CpuThread);
            Assert.AreEqual(a.Flags, b.Flags);
            Assert.AreEqual(a.GameInFront, b.GameInFront);
        }

        // ---- the format ----

        [TestMethod]
        public void WrittenAndReadBackIsTheSame()
        {
            var c = Check(Start, 3, "Mirage, high settings", true);
            c.Info.End = new DateTime(2026, 12, 20, 19, 26, 40);
            c.Samples[1] = new GpuSample { Time = 1, Load = 12 };                         // only a load: the rest wasn't read
            c.Samples[2].Time = 5;                                                       // a missed update leaves a gap
            c.Samples[2].Flags = GpuLimits.Temperature | GpuLimits.Overheating | (1UL << 63);
            c.Samples[0].GameInFront = true;
            c.Samples[2].GameInFront = false;

            var back = Parse(Text(c));
            var i = back.Info;
            Assert.AreEqual(1, i.Format);
            Assert.AreEqual("2.1.0", i.App);
            Assert.AreEqual(Start, i.Start);
            Assert.AreEqual(c.Info.End, i.End);
            Assert.AreEqual("NVIDIA GeForce RTX 4080 SUPER", i.Gpu);
            Assert.AreEqual(0x10DE, i.VendorId);
            Assert.AreEqual(0x2702, i.DeviceId);
            Assert.AreEqual("591.44", i.Driver);
            Assert.AreEqual("F12", i.Bios);
            Assert.AreEqual("cs2.exe", i.Game);
            Assert.AreEqual("Mirage, high settings", i.Note);
            Assert.IsTrue(i.Pinned);
            Assert.AreEqual(2, i.GameSeconds, "the samples at 30%+ load");
            Assert.IsNull(i.Path);
            Assert.IsFalse(i.ReadOnly);
            Assert.AreEqual(3, back.Samples.Count);
            for (int k = 0; k < 3; k++) AssertSame(c.Samples[k], back.Samples[k]);
            Assert.AreEqual(Text(c), Text(back), "written again, it's the same file");
        }

        [TestMethod]
        public void TheFileIsPlainCsvInAnyLanguage()
        {
            var c = Check(Start, 1, "Mirage, high settings");
            c.Info.End = new DateTime(2026, 12, 20, 19, 26, 40);
            c.Samples.Add(new GpuSample { Time = 5, Load = 12 });
            c.Samples.Add(new GpuSample { Time = 6, Load = 12, GameInFront = true });   // a capped game: counted under 30%
            var lines = Text(c).Split(new[] { "\r\n" }, StringSplitOptions.None);
            CollectionAssert.AreEqual(new[]
            {
                "# Is It Cooked? GPU check",
                "# format: 1",
                "# app: 2.1.0",
                "# start: 2026-12-20 19:02:11",
                "# end: 2026-12-20 19:26:40",
                "# gpu: NVIDIA GeForce RTX 4080 SUPER [10DE:2702]",
                "# driver: 591.44",
                "# bios: F12",
                "# game: cs2.exe",
                "# note: Mirage, high settings",
                "# pinned: no",
                "# gameseconds: 2",
                "time,counted,load,clock,maxclock,temp,hotspot,power,powerlimit,vram,vramtotal,pciegen,pcielanes,pciemaxgen,pciemaxlanes,cputhread,flags,gamefront",
                "0,1,96.5,2610,3105,74.25,86,310.4,320,9318.5,16376,4,16,4,16,45.5,4,",
                "5,0,12,,,,,,,,,,,,,,,",
                "6,1,12,,,,,,,,,,,,,,,1",
                "",
            }, lines);
        }

        [TestMethod]
        public void UnknownIdsAndEmptyFieldsStayEmpty()
        {
            var c = new GpuCheckFile { Info = new GpuCheckInfo { Start = Start, Gpu = "AMD Radeon RX 7900 XTX" } };
            var text = Text(c);
            StringAssert.Contains(text, "# gpu: AMD Radeon RX 7900 XTX\r\n");
            StringAssert.Contains(text, "# note:\r\n");
            var back = Parse(text);
            Assert.AreEqual("AMD Radeon RX 7900 XTX", back.Info.Gpu);
            Assert.AreEqual(0, back.Info.VendorId);
            Assert.AreEqual("", back.Info.Note);
            Assert.AreEqual(0, back.Samples.Count);
        }

        [TestMethod]
        public void AnOldFormatIsRead()
        {
            var c = Parse(
                "# Is It Cooked? GPU check",
                "# format: 0",
                "# start: 2026-12-20 19:02:11",
                "# gpu: AMD Radeon RX 7900 XTX",
                "time,temp,load,clock",
                "0,70,95,2500",
                "1,71.5,96,2510");
            Assert.AreEqual(0, c.Info.Format);
            Assert.AreEqual(Start, c.Info.Start);
            Assert.AreEqual("AMD Radeon RX 7900 XTX", c.Info.Gpu);
            Assert.AreEqual("", c.Info.Driver);
            Assert.IsFalse(c.Info.Pinned);
            Assert.AreEqual(2, c.Samples.Count);
            Assert.AreEqual(71.5, c.Samples[1].TempC);
            Assert.AreEqual(96.0, c.Samples[1].Load);
            Assert.AreEqual(2510.0, c.Samples[1].ClockMhz);
            Assert.IsNull(c.Samples[1].Flags, "no flags column: no flags");
            Assert.IsNull(c.Samples[1].GameInFront, "no gamefront column (2.1.0): only 30% load counts");
            Assert.IsNull(c.Samples[1].PcieGen);
            Assert.AreEqual(2, c.Info.GameSeconds, "no gameseconds line (2.1.4 and older): worked out from the samples");
        }

        [TestMethod]
        public void TheSamplesHaveTheLastWordOnGameTime()
        {
            var c = Parse(
                "# Is It Cooked? GPU check",
                "# format: 1",
                "# gameseconds: 600",   // edited by hand, or wrong
                "time,load",
                "0,95",
                "1,12");
            Assert.AreEqual(1, c.Info.GameSeconds);
        }

        [TestMethod]
        public void ANewerFormatIsReadAsFarAsItGoes()
        {
            var c = Parse(
                "# Is It Cooked? GPU check",
                "# format: 2",
                "# start: 2026-12-20 19:02:11",
                "# frametimes: presentmon",
                "# game: cs2.exe",
                "flags,time,fps,load,newthing",
                "4,0,144,97,abc",
                "32,1,140,98,def");
            Assert.AreEqual(2, c.Info.Format);
            Assert.AreEqual("cs2.exe", c.Info.Game);
            Assert.AreEqual(2, c.Samples.Count);
            Assert.AreEqual(1, c.Samples[1].Time);
            Assert.AreEqual(98.0, c.Samples[1].Load);
            Assert.AreEqual(GpuLimits.Temperature, c.Samples[1].Flags);
        }

        [TestMethod]
        public void BrokenLinesAreSkipped()
        {
            var c = Parse(
                ((char)0xFEFF) + "# Is It Cooked? GPU check",   // a byte order mark
                "# start: not a date",
                "# pinned: maybe",
                "# a line without a key",
                "time,counted,load,clock",
                "0,1,95,2500",
                "1,1,ninety,2500",       // not a number
                "2,1,95",                // cut off
                "3,1,95,2500,9",         // a cell too many
                "x,1,95,2500",           // no time
                "4,1,NaN,2500",
                "4,1,95,Infinity",
                "-1,1,95,2500",
                "",
                "   ",
                "5,1,95.5,2500",
                "5,1,95,2500",           // the same second again
                "4,1,95,2500",           // back in time
                "6,1,,2500",             // an empty cell is just not read
                "# a comment among the samples",
                "7,0,12,1200");
            Assert.IsNotNull(c);
            Assert.AreEqual(default(DateTime), c.Info.Start);
            Assert.IsFalse(c.Info.Pinned);
            CollectionAssert.AreEqual(new[] { 0, 5, 6, 7 }, c.Samples.Select(s => s.Time).ToList());
            Assert.AreEqual(95.5, c.Samples[1].Load);
            Assert.IsNull(c.Samples[2].Load);
        }

        [TestMethod]
        public void AFileThatIsntACheckIsNull()
        {
            Assert.IsNull(GpuCheckStore.Read(null));
            Assert.IsNull(Parse(""));
            Assert.IsNull(Parse("time,load", "0,95"));
            Assert.IsNull(Parse("Time,CPU Package [°C],GPU Core [°C]", "2026-12-20 19:02:11,60,70"), "a sensor recording");

            Directory.CreateDirectory(folder);
            string notCheck = Path.Combine(folder, "20261220-190211.csv");
            File.WriteAllText(notCheck, "hello,world\r\n1,2\r\n");
            Assert.IsNull(GpuCheckStore.Load(notCheck));
            Assert.IsNull(GpuCheckStore.Open(notCheck));
            Assert.AreEqual(0, GpuCheckStore.List(folder).Count);
            Assert.IsNull(GpuCheckStore.Load(Path.Combine(folder, "missing.csv")));
            Assert.IsNull(GpuCheckStore.Load(folder), "a folder");
            Assert.IsNull(GpuCheckStore.Load(null));
            Assert.IsNull(GpuCheckStore.Load("bad|name.csv"));
        }

        [TestMethod]
        public void AFileOver5MbIsRefused()
        {
            string path = GpuCheckStore.Save(Check(Start), folder);
            string friend = Path.Combine(root, "friend.csv");
            var sb = new StringBuilder(Text(Check(Start.AddMinutes(1))));
            while (sb.Length <= GpuCheckStore.MaxFileBytes) sb.Append("# padding padding padding padding padding padding padding padding\r\n");
            File.WriteAllText(friend, sb.ToString());
            File.Copy(friend, Path.Combine(folder, "20261220-190311.csv"));

            Assert.IsNull(GpuCheckStore.Open(friend));
            Assert.IsNull(GpuCheckStore.Load(friend));
            Assert.IsNull(GpuCheckStore.Export(friend, root));
            CollectionAssert.AreEqual(new[] { path }, GpuCheckStore.List(folder).Select(i => i.Path).ToList(), "the big one isn't listed");
            Assert.IsNotNull(GpuCheckStore.Open(path), "a normal one opens");
        }

        [TestMethod]
        public void ANoteKeepsCommasAndQuotesOnOneLine()
        {
            string ls = ((char)0x2028).ToString();
            Assert.AreEqual("a b c d", GpuCheckStore.OneLine("a\tb" + ls + "c\r\n\r\nd\n"));
            Assert.AreEqual("", GpuCheckStore.OneLine(null));

            string path = GpuCheckStore.Save(Check(Start, 5, "Mirage, \"high\" settings\r\nsecond line,\nthird"), folder);
            var c = GpuCheckStore.Load(path);
            Assert.AreEqual("Mirage, \"high\" settings second line, third", c.Info.Note);
            Assert.AreEqual(5, c.Samples.Count);
            Assert.AreEqual(1, File.ReadAllLines(path).Count(l => l.StartsWith("# note:")));

            Assert.IsTrue(GpuCheckStore.SetNote(path, "Dust 2, \"low\"\r\nnew paste, 'quotes'"));
            c = GpuCheckStore.Load(path);
            Assert.AreEqual("Dust 2, \"low\" new paste, 'quotes'", c.Info.Note);
            Assert.AreEqual(5, c.Samples.Count, "the samples are untouched");
            Assert.AreEqual("cs2.exe", c.Info.Game);

            Assert.IsTrue(GpuCheckStore.SetNote(path, ""));
            Assert.AreEqual("", GpuCheckStore.Load(path).Info.Note);
        }

        // ---- the folder ----

        [TestMethod]
        public void SaveNamesTheFileAfterItsStart()
        {
            var c = Check(Start);
            string path = GpuCheckStore.Save(c, folder);
            Assert.AreEqual(Path.Combine(folder, "20261220-190211.csv"), path);
            Assert.AreEqual(path, c.Info.Path);
            Assert.AreEqual(Path.Combine(folder, "20261220-190211-2.csv"), GpuCheckStore.Save(Check(Start), folder), "two in the same second");
            Assert.AreEqual(Path.Combine(folder, "20261220-190211-3.csv"), GpuCheckStore.Save(Check(Start), folder));
            Assert.AreEqual(0, Directory.GetFiles(folder, "*.tmp").Length, "no temporary files left");

            var later = GpuCheckStore.Save(Check(Start.AddDays(1)), folder);
            var list = GpuCheckStore.List(folder);
            Assert.AreEqual(4, list.Count);
            Assert.AreEqual(later, list[0].Path, "newest first");
            Assert.AreEqual("cs2.exe", list[0].Game);
            Assert.AreEqual(10, list[0].GameSeconds, "from the header");
            Assert.AreEqual(10, c.Info.GameSeconds, "set when saved");

            var loaded = GpuCheckStore.Load(later);
            Assert.AreEqual(10, loaded.Samples.Count);
            Assert.AreEqual(later, loaded.Info.Path);
            Assert.IsFalse(loaded.Info.ReadOnly);
        }

        [TestMethod]
        public void TheListWorksOutAnOldChecksGameTime()
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "20261207-045637.csv");
            File.WriteAllLines(path, new[]
            {
                "# Is It Cooked? GPU check",
                "# format: 1",
                "# app: 2.1.1",
                "# start: 2026-12-07 04:56:37",
                "# end: 2026-12-07 05:07:37",   // 11 minutes recorded
                "time,counted,load",
                "0,1,95",
                "1,1,96",
                "2,0,20",
            });
            var info = GpuCheckStore.List(folder).Single();
            Assert.AreEqual(2, info.GameSeconds);
            Assert.AreEqual(path, info.Path);
            Assert.AreEqual(new DateTime(2026, 12, 7, 5, 7, 37), info.End);
        }

        [TestMethod]
        public void WithoutAFolderTheDataDirIsUsed()
        {
            Assert.AreEqual(root, GpuCheckStore.DataDir);
            Assert.AreEqual(folder, GpuCheckStore.Folder);
            string path = GpuCheckStore.Save(Check(Start));
            Assert.AreEqual(Path.Combine(folder, "20261220-190211.csv"), path);
            Assert.AreEqual(1, GpuCheckStore.List().Count);
            Assert.AreEqual(1, GpuCheckStore.ClearAll());
        }

        [TestMethod]
        public void TheNewest50AreKeptAndPinnedOnesAlways()
        {
            var pinned1 = GpuCheckStore.Save(Check(Start.AddDays(-100), pinned: true), folder);
            var pinned2 = GpuCheckStore.Save(Check(Start.AddDays(-99), pinned: true), folder);
            File.WriteAllText(Path.Combine(folder, "notes.csv"), "mine");
            File.WriteAllText(Path.Combine(folder, "readme.txt"), "mine");
            var paths = new List<string>();
            for (int i = 0; i < 55; i++) paths.Add(GpuCheckStore.Save(Check(Start.AddMinutes(i), 2), folder));

            var list = GpuCheckStore.List(folder);
            Assert.AreEqual(52, list.Count);
            Assert.AreEqual(GpuCheckStore.Keep, list.Count(i => !i.Pinned));
            CollectionAssert.IsSubsetOf(new[] { pinned1, pinned2 }, list.Select(i => i.Path).ToList(), "pinned checks are never removed");
            for (int i = 0; i < 5; i++) Assert.IsFalse(File.Exists(paths[i]), "the oldest unpinned went first");
            Assert.IsTrue(File.Exists(paths[5]));
            Assert.IsTrue(File.Exists(Path.Combine(folder, "notes.csv")), "only check files are touched");
            Assert.IsTrue(File.Exists(Path.Combine(folder, "readme.txt")));
            Assert.AreEqual(0, GpuCheckStore.Prune(folder));

            // Unpinning one makes it the oldest unpinned check, so the next prune removes it.
            Assert.IsTrue(GpuCheckStore.SetPinned(pinned1, false));
            Assert.AreEqual(1, GpuCheckStore.Prune(folder));
            Assert.IsFalse(File.Exists(pinned1));
            Assert.IsTrue(File.Exists(pinned2));
        }

        [TestMethod]
        public void PinNoteAndDeleteChangeOnlyThatCheck()
        {
            var c = Check(Start, 5, "Mirage");
            string path = GpuCheckStore.Save(c, folder);
            string before = File.ReadAllText(path);

            Assert.IsTrue(GpuCheckStore.SetPinned(path, true));
            Assert.IsTrue(GpuCheckStore.Load(path).Info.Pinned);
            Assert.AreEqual(before.Replace("# pinned: no", "# pinned: yes"), File.ReadAllText(path), "only the pin line changed");
            Assert.IsTrue(GpuCheckStore.SetPinned(path, false));
            Assert.AreEqual(before, File.ReadAllText(path));

            var info = GpuCheckStore.List(folder).Single();
            Assert.IsTrue(GpuCheckStore.SetPinned(info, true));
            Assert.IsTrue(info.Pinned, "the listed check follows");
            Assert.IsTrue(GpuCheckStore.SetNote(info, "Dust 2\r\nlow"));
            Assert.AreEqual("Dust 2 low", info.Note);
            Assert.AreEqual("Dust 2 low", GpuCheckStore.Load(path).Info.Note);

            Assert.IsTrue(GpuCheckStore.Delete(info));
            Assert.IsFalse(File.Exists(path));
            Assert.IsFalse(GpuCheckStore.Delete(path), "already gone");
            Assert.IsFalse(GpuCheckStore.SetPinned(path, true));
            Assert.IsFalse(Directory.GetFiles(folder).Any(), "no temporary files left");
        }

        [TestMethod]
        public void OnlyCheckFilesAreChanged()
        {
            Directory.CreateDirectory(folder);
            string fake = Path.Combine(folder, "20261221-000000.csv");
            File.WriteAllText(fake, "time,load\r\n0,95\r\n");
            Assert.IsFalse(GpuCheckStore.SetPinned(fake, true));
            Assert.IsFalse(GpuCheckStore.SetNote(fake, "x"));
            Assert.IsFalse(GpuCheckStore.Delete(fake));
            Assert.AreEqual("time,load\r\n0,95\r\n", File.ReadAllText(fake));

            // A check under another name (a copy someone exported) is left alone too.
            string renamed = Path.Combine(folder, "my check.csv");
            File.WriteAllText(renamed, Text(Check(Start)));
            Assert.IsFalse(GpuCheckStore.SetPinned(renamed, true));
            Assert.IsFalse(GpuCheckStore.Delete(renamed));
            Assert.IsTrue(File.Exists(renamed));
            Assert.IsFalse(GpuCheckStore.Delete((string)null));
            Assert.IsFalse(GpuCheckStore.SetPinned((string)null, true));
        }

        [TestMethod]
        public void ClearAllDeletesEveryCheckPinnedToo()
        {
            GpuCheckStore.Save(Check(Start), folder);
            GpuCheckStore.Save(Check(Start.AddHours(1), pinned: true), folder);
            GpuCheckStore.Save(Check(Start.AddHours(2)), folder);
            File.WriteAllText(Path.Combine(folder, "20261222-000000.csv"), "not a check");
            File.WriteAllText(Path.Combine(folder, "notes.csv"), Text(Check(Start)));
            File.WriteAllText(Path.Combine(folder, "readme.txt"), "mine");

            Assert.AreEqual(3, GpuCheckStore.ClearAll(folder));
            Assert.AreEqual(0, GpuCheckStore.List(folder).Count);
            Assert.AreEqual(3, Directory.GetFiles(folder).Length, "only check files are deleted");
            Assert.AreEqual(0, GpuCheckStore.ClearAll(folder));
            Assert.AreEqual(0, GpuCheckStore.ClearAll(Path.Combine(root, "missing")));
        }

        [TestMethod]
        public void ExportCopiesAndOpenIsReadOnly()
        {
            string docs = Path.Combine(root, "Documents");
            string path = GpuCheckStore.Save(Check(Start, 5, "Mirage", true), folder);
            string copy = GpuCheckStore.Export(path, docs);
            Assert.AreEqual(Path.Combine(docs, "IsItCooked-gpu-check-20261220-1902.csv"), copy);
            CollectionAssert.AreEqual(File.ReadAllBytes(path), File.ReadAllBytes(copy), "a plain copy");
            Assert.AreEqual(Path.Combine(docs, "IsItCooked-gpu-check-20261220-1902-2.csv"), GpuCheckStore.Export(path, docs), "an earlier export is kept");
            Assert.IsNull(GpuCheckStore.Export(Path.Combine(folder, "missing.csv"), docs));

            var opened = GpuCheckStore.Open(copy);
            Assert.IsTrue(opened.Info.ReadOnly);
            Assert.AreEqual(copy, opened.Info.Path);
            Assert.AreEqual("Mirage", opened.Info.Note);
            Assert.AreEqual(5, opened.Samples.Count);
            Assert.AreEqual(1, GpuCheckStore.List(folder).Count, "not added to the list");

            // Someone else's check can't be pinned, noted, deleted or saved into the list, whatever its file is called.
            string friend = Path.Combine(root, "Downloads", "20261219-200000.csv");
            Directory.CreateDirectory(Path.GetDirectoryName(friend));
            File.Copy(path, friend);
            var theirs = GpuCheckStore.Open(friend);
            Assert.IsFalse(GpuCheckStore.SetPinned(theirs.Info, false));
            Assert.IsFalse(GpuCheckStore.SetNote(theirs.Info, "mine now"));
            Assert.IsFalse(GpuCheckStore.Delete(theirs.Info));
            Assert.IsNull(GpuCheckStore.Save(theirs, folder));
            Assert.IsTrue(theirs.Info.Pinned);
            Assert.AreEqual("Mirage", theirs.Info.Note);
            CollectionAssert.AreEqual(File.ReadAllBytes(path), File.ReadAllBytes(friend));
            Assert.IsFalse(GpuCheckStore.Delete(copy), "an exported copy isn't a saved check");
            Assert.IsTrue(File.Exists(copy));
        }
    }
}
