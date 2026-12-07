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
    /// The Games page's Crashes tab: reading a game's crashes from events, error reports and crash dumps, counting each once,
    /// and the likely cause with its steps and buttons. Files go in a throwaway folder (and <see cref="FakeSteam"/>), never
    /// the real WER or Steam folders.
    /// </summary>
    [TestClass]
    public class GameCrashesTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 6, 12, 0, 0);
        static readonly GameProfile Cs2 = Games.Cs2;
        static readonly string Id1 = "9054c6d8-1c38-4bd9-85db-78b9ab4faa44", Id2 = "43dc9e0c-22a5-4a3f-bc90-b156e8355b23";

        [TestInitialize]
        public void Init() { System.Threading.Thread.CurrentThread.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture; }

        static CrashEvent AppError(DateTime t, string module = "client.dll", string code = "c0000005", string app = "cs2.exe", string id = null)
        {
            return new CrashEvent { Time = t, Category = "App crash", Source = "Application Error", Id = 1000, Summary = app + " crashed in " + module + " (0x" + code + ")", ReportId = id };
        }

        static CrashEvent Hang(DateTime t, string id = null)
        {
            return new CrashEvent { Time = t, Category = "App crash", Source = "Application Hang", Id = 1002, Summary = GameCrashes.HangSummary("cs2.exe"), ReportId = id };
        }

        static CrashEvent Report(DateTime t, string module = "client.dll", uint code = 0xC0000005, string id = null, string folder = @"C:\WER\AppCrash_cs2.exe_1")
        {
            return new CrashEvent { Time = t, Category = "App crash", Source = "WER APPCRASH", Summary = GameCrashes.CrashSummary("cs2.exe", module, code), ReportId = id, Files = new List<string> { folder } };
        }

        static CrashEvent DumpEvent(DateTime t, string source, string path, string module = "client.dll", uint code = 0xC0000005)
        {
            return GameCrashFiles.FromDump(new MinidumpInfo { Time = t, MainModule = "cs2.exe", FaultModule = module, Code = code }, Cs2, path, source, t);
        }

        static CrashEvent Other(string category, DateTime t) { return new CrashEvent { Time = t, Category = category, Source = "test", Summary = category, Severity = 2 }; }

        // ---- reading ----

        [TestMethod]
        public void ReadsTheGamesCrashesAndFreezesFromEvents()
        {
            var c = GameCrashes.FromEvent(AppError(Now, "nvwgf2umx.dll", "c0000005", id: Id1), Cs2);
            Assert.IsNotNull(c);
            Assert.AreEqual("nvwgf2umx.dll", c.Module);
            Assert.AreEqual(0xC0000005u, c.Code);
            Assert.AreEqual(Id1, c.ReportId);
            Assert.AreEqual(CrashOrigin.EventLog, c.Origin);
            Assert.IsFalse(c.Hang);

            var h = GameCrashes.FromEvent(Hang(Now), Cs2);
            Assert.IsTrue(h.Hang);
            Assert.IsNull(h.Module);

            Assert.AreEqual("0x" + "c0000005", "0x" + GameCrashes.CrashSummary("cs2.exe", "x.dll", 0xC0000005).Split('x').Last().TrimEnd(')'));
            Assert.IsNull(GameCrashes.FromEvent(AppError(Now, app: "chrome.exe"), Cs2), "another program");
            Assert.IsNull(GameCrashes.FromEvent(new CrashEvent { Time = Now, Category = "GPU", Summary = "cs2.exe crashed in x.dll (0x1)" }, Cs2), "not an app crash");
            Assert.IsNull(GameCrashes.FromEvent(AppError(Now, "unknown"), Cs2).Module, "Windows says 'unknown' when it doesn't know");
            Assert.AreEqual(0u, GameCrashes.FromEvent(AppError(Now, code: ""), Cs2).Code);
            Assert.IsNull(GameCrashes.FromEvent(new CrashEvent { Time = Now, Category = "App crash", Summary = "CS2.EXE crashed in a.dll (0x1)", ReportId = "not a guid" }, Cs2).ReportId);
        }

        static readonly string[] CrashReport =
        {
            "Version=1", "EventType=APPCRASH", "EventTime=134321818164276184", "ReportIdentifier=57ea5522-63fa-4556-8e93-3fcfb55fe059",
            "IntegratorReportIdentifier=" + "9054c6d8-1c38-4bd9-85db-78b9ab4faa44", "NsAppName=cs2.exe",
            "Sig[0].Name=Application Name", "Sig[0].Value=cs2.exe", "Sig[1].Name=Application Version", "Sig[1].Value=1.40.6.4",
            "Sig[3].Name=Fault Module Name", "Sig[3].Value=nvwgf2umx.dll", "Sig[6].Name=Exception Code", "Sig[6].Value=c0000005",
            "Sig[7].Name=Exception Offset", "Sig[7].Value=00005859", "FriendlyEventName=Stopped working", "AppName=Counter-Strike 2",
        };

        [TestMethod]
        public void ReadsWindowsErrorReports()
        {
            var e = GameCrashFiles.FromReport(CrashReport, Cs2, @"C:\WER\AppCrash_cs2.exe_x");
            Assert.AreEqual(DateTime.FromFileTime(134321818164276184), e.Time);
            Assert.AreEqual("App crash", e.Category);
            Assert.AreEqual("cs2.exe crashed in nvwgf2umx.dll (0xc0000005)", e.Summary);
            Assert.AreEqual(Id1, e.ReportId, "the id the event log's crash has too");
            CollectionAssert.AreEqual(new[] { @"C:\WER\AppCrash_cs2.exe_x" }, e.Files);

            // A buffer overrun puts the code in another slot: the fields are found by name.
            var bex = new[] { "EventType=BEX64", "EventTime=134321818164276184", "Sig[0].Name=Application Name", "Sig[0].Value=cs2.exe",
                              "Sig[3].Name=Fault Module Name", "Sig[3].Value=engine2.dll", "Sig[6].Name=Exception Offset", "Sig[6].Value=0000abcd",
                              "Sig[7].Name=Exception Code", "Sig[7].Value=c0000409" };
            Assert.AreEqual("cs2.exe crashed in engine2.dll (0xc0000409)", GameCrashFiles.FromReport(bex, Cs2, "x").Summary);

            var hang = new[] { "EventType=AppHangB1", "EventTime=134321818164276184", "Sig[0].Name=Application Name", "Sig[0].Value=cs2.exe",
                               "Sig[3].Name=Hang Signature", "Sig[3].Value=abcd" };
            Assert.AreEqual("cs2.exe stopped responding", GameCrashFiles.FromReport(hang, Cs2, "x").Summary);

            Assert.IsNull(GameCrashFiles.FromReport(CrashReport.Select(l => l.Replace("=cs2.exe", "=chrome.exe")), Cs2, "x"), "another program");
            Assert.IsNull(GameCrashFiles.FromReport(CrashReport.Select(l => l.Replace("APPCRASH", "RADAR_PRE_LEAK_64")), Cs2, "x"), "a memory leak report isn't a crash");
            Assert.IsNull(GameCrashFiles.FromReport(CrashReport.Where(l => !l.StartsWith("EventTime")), Cs2, "x"));
            Assert.IsNull(GameCrashFiles.FromReport(new string[0], Cs2, "x"));
            Assert.IsNull(GameCrashFiles.FromReport(null, Cs2, "x"));
        }

        /// <summary>A minimal minidump: the header, a module list and an exception, like the ones the game and Steam write.</summary>
        internal static byte[] FakeDump(uint stamp, uint code, ulong address, params Tuple<string, ulong, uint>[] modules)
        {
            const int moduleRva = 56;
            int pos = moduleRva + 4 + 108 * modules.Length;
            var names = new List<int>();
            foreach (var m in modules) { names.Add(pos); pos += 4 + Encoding.Unicode.GetByteCount(m.Item1) + 2; }
            int exception = pos;
            var ms = new MemoryStream();
            var w = new BinaryWriter(ms);
            w.Write(0x504D444Du); w.Write(0xA793u); w.Write(2u); w.Write(32u); w.Write(0u); w.Write(stamp); w.Write(0UL);
            w.Write(4u); w.Write((uint)(4 + 108 * modules.Length)); w.Write((uint)moduleRva);
            w.Write(6u); w.Write(168u); w.Write((uint)exception);
            w.Write((uint)modules.Length);
            for (int i = 0; i < modules.Length; i++)
            {
                w.Write(modules[i].Item2); w.Write(modules[i].Item3); w.Write(0u); w.Write(0u); w.Write((uint)names[i]); w.Write(new byte[108 - 24]);
            }
            foreach (var m in modules) { var b = Encoding.Unicode.GetBytes(m.Item1); w.Write((uint)b.Length); w.Write(b); w.Write((ushort)0); }
            w.Write(1u); w.Write(0u); w.Write(code); w.Write(0u); w.Write(0UL); w.Write(address); w.Write(new byte[168 - 32]);
            return ms.ToArray();
        }

        internal static byte[] Cs2Dump(uint stamp, string faultModule = "client.dll", uint code = 0xC0000005, string exe = "cs2.exe")
        {
            return FakeDump(stamp, code, 0x7FF800001234,
                Tuple.Create(@"C:\Steam\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\" + exe, 0x7FF700000000UL, 0x100000u),
                Tuple.Create(@"C:\Steam\steamapps\common\Counter-Strike Global Offensive\game\csgo\bin\win64\" + faultModule, 0x7FF800000000UL, 0x200000u));
        }

        [TestMethod]
        public void ReadsCrashDumps()
        {
            uint stamp = 1796612009;
            var info = Minidump.Read(new MemoryStream(Cs2Dump(stamp, "nvwgf2umx.dll", 0xC0000005)));
            Assert.AreEqual("cs2.exe", info.MainModule);
            Assert.AreEqual("nvwgf2umx.dll", info.FaultModule);
            Assert.AreEqual(0xC0000005u, info.Code);
            Assert.AreEqual(DateTimeOffset.FromUnixTimeSeconds(stamp).LocalDateTime, info.Time);

            var outside = Minidump.Read(new MemoryStream(FakeDump(0, 0x80000003, 0x10, Tuple.Create("steam.exe", 0x1000UL, 0x10u))));
            Assert.IsNull(outside.FaultModule, "an address outside every module");
            Assert.IsNull(outside.Time, "no time stamp");

            Assert.IsNull(Minidump.Read(new MemoryStream(Encoding.ASCII.GetBytes("PAGEDU64 is a kernel dump, not this"))));
            Assert.IsNull(Minidump.Read(new MemoryStream(new byte[0])));
            var cut = Cs2Dump(stamp).Take(60).ToArray();
            var truncated = Minidump.Read(new MemoryStream(cut));
            Assert.IsTrue(truncated == null || truncated.MainModule == null, "a cut-off dump gives nothing, and doesn't throw");
            Assert.IsNull(Minidump.Read(@"Z:\no\such\dump.mdmp"));

            Assert.IsNull(GameCrashFiles.FromDump(Minidump.Read(new MemoryStream(Cs2Dump(stamp, exe: "steamwebhelper.exe"))), Cs2, "x", GameCrashes.SteamDumpSource, Now),
                "Steam's own dumps aren't the game's");
        }

        // ---- counting each crash once ----

        [TestMethod]
        public void OneCrashInTheLogAReportAndTwoDumpsCountsOnce()
        {
            var t = Now.AddDays(-1);
            var events = new List<CrashEvent>
            {
                AppError(t, id: Id1),
                Report(t.AddSeconds(1), id: Id1),
                DumpEvent(t.AddSeconds(-2), GameCrashes.GameDumpSource, @"C:\game\cs2_a.mdmp"),
                DumpEvent(t.AddSeconds(-2), GameCrashes.SteamDumpSource, @"C:\Steam\dumps\crash_cs2.exe_a.dmp"),
            };
            var crashes = GameCrashes.Find(events, Cs2, DateTime.MinValue);
            Assert.AreEqual(1, crashes.Count);
            Assert.AreEqual(CrashOrigin.EventLog, crashes[0].Origin, "the event the Crashes page shows stays the crash's row");
            Assert.AreEqual(4, crashes[0].Origins.Count);
            CollectionAssert.AreEquivalent(new[] { @"C:\WER\AppCrash_cs2.exe_1", @"C:\game\cs2_a.mdmp", @"C:\Steam\dumps\crash_cs2.exe_a.dmp" }, crashes[0].Files);
        }

        [TestMethod]
        public void SeparateCrashesStaySeparate()
        {
            var t = Now.AddDays(-1);
            // Two crashes in the log a minute apart: each place records a crash once.
            Assert.AreEqual(2, GameCrashes.Find(new[] { AppError(t, id: Id1), AppError(t.AddMinutes(1), id: Id2) }, Cs2, DateTime.MinValue).Count);
            Assert.AreEqual(2, GameCrashes.Find(new[] { AppError(t), AppError(t.AddSeconds(30)) }, Cs2, DateTime.MinValue).Count);
            // Two dumps a minute apart.
            Assert.AreEqual(2, GameCrashes.Find(new[] { DumpEvent(t, GameCrashes.GameDumpSource, "a"), DumpEvent(t.AddMinutes(1), GameCrashes.GameDumpSource, "b") }, Cs2, DateTime.MinValue).Count);
            // A dump long before the logged crash.
            Assert.AreEqual(2, GameCrashes.Find(new[] { AppError(t), DumpEvent(t.AddMinutes(-5), GameCrashes.GameDumpSource, "a") }, Cs2, DateTime.MinValue).Count);
            // A freeze and a crash at the same time.
            Assert.AreEqual(2, GameCrashes.Find(new[] { AppError(t), Hang(t) }, Cs2, DateTime.MinValue).Count);
            // A report and a logged crash at the same time that crashed in different modules.
            Assert.AreEqual(2, GameCrashes.Find(new[] { AppError(t, "client.dll"), Report(t, "engine2.dll") }, Cs2, DateTime.MinValue).Count);
            // The second dump of a pair matches the nearer crash, so two crashes with two dumps each are still two.
            var four = new[]
            {
                DumpEvent(t, GameCrashes.GameDumpSource, "g1"), DumpEvent(t.AddSeconds(1), GameCrashes.SteamDumpSource, "s1"),
                DumpEvent(t.AddSeconds(90), GameCrashes.GameDumpSource, "g2"), DumpEvent(t.AddSeconds(91), GameCrashes.SteamDumpSource, "s2"),
            };
            var two = GameCrashes.Find(four, Cs2, DateTime.MinValue);
            Assert.AreEqual(2, two.Count);
            CollectionAssert.AreEquivalent(new[] { "g2", "s2" }, two[0].Files, "newest first, each with its own dumps");
        }

        [TestMethod]
        public void TheScanAddsOnlyCrashesItHasNotSeen()
        {
            var t = Now.AddDays(-1);
            var logged = AppError(t, id: Id1);
            logged.Detail = "Faulting application name: cs2.exe";
            var events = new List<CrashEvent> { logged, AppError(t, app: "chrome.exe"), Other("GPU", t) };
            var found = new[]
            {
                DumpEvent(t.AddSeconds(-3), GameCrashes.SteamDumpSource, @"C:\Steam\dumps\crash_cs2.exe_1.dmp"),
                Report(t, id: Id1, folder: @"C:\WER\AppCrash_cs2.exe_1"),
                DumpEvent(t.AddSeconds(-3), GameCrashes.GameDumpSource, @"C:\game\cs2_1.mdmp"),
                DumpEvent(t.AddDays(-2), GameCrashes.GameDumpSource, @"C:\game\cs2_0.mdmp"),   // only in a dump
            };
            GameCrashFiles.MergeInto(events, found, Cs2);
            Assert.AreEqual(4, events.Count, "one new crash; the rest were the logged crash");
            Assert.AreEqual(3, logged.Files.Count);
            StringAssert.Contains(logged.Detail, "Also in: " + @"C:\game\cs2_1.mdmp");
            Assert.AreEqual(GameCrashes.GameDumpSource, events[3].Source);
            Assert.AreEqual(2, GameCrashes.Find(events, Cs2, DateTime.MinValue).Count);

            GameCrashFiles.MergeInto(events, found, Cs2);
            Assert.AreEqual(4, events.Count, "a second scan of the same files adds nothing");
        }

        // ---- likely causes ----

        static CrashDiagnosis Why(GameCrash c, params CrashEvent[] events) { return GameCrashes.Diagnose(c, events, false); }
        static GameCrash Crash(string module = "client.dll", uint code = 0xC0000005, DateTime? t = null)
        {
            return GameCrashes.FromEvent(AppError(t ?? Now, module, code.ToString("x8")), Cs2);
        }

        [TestMethod]
        public void ACrashInTheGpuDriverIsTheGpuDriver()
        {
            foreach (var m in new[] { "nvwgf2umx.dll", "nvldumdx.dll", "nvgpucomp64.dll", "NVWGF2UMX.DLL" })
            {
                var d = Why(Crash(m));
                Assert.AreEqual(GameCrashCause.GpuDriver, d.Cause, m);
                Assert.AreEqual("NVIDIA", d.GpuMaker, m);
            }
            Assert.AreEqual("AMD", Why(Crash("amdxx64.dll")).GpuMaker);
            Assert.AreEqual("AMD", Why(Crash("atidxx64.dll")).GpuMaker);
            Assert.AreEqual("Intel", Why(Crash("igd10iumd64.dll")).GpuMaker);
            Assert.AreEqual("Crashed in the NVIDIA driver (nvwgf2umx.dll).", Why(Crash("nvwgf2umx.dll")).Detail);
            Assert.AreEqual(GameCrashCause.GpuDriver, Why(Crash("d3d11.dll", 0x887A0005)).Cause, "DXGI_ERROR_DEVICE_REMOVED");
            Assert.IsNull(GameCrashes.GpuDriverMaker("client.dll"));
            Assert.IsNull(GameCrashes.GpuDriverMaker(null));
        }

        [TestMethod]
        public void GpuAndHardwareErrorsNearACrashPointAtTheGpuOrRam()
        {
            var c = Crash("client.dll", 0xC0000005, Now);
            Assert.AreEqual(GameCrashCause.GpuDriver, Why(c, Other("GPU", Now.AddMinutes(-1))).Cause, "a GPU hang just before");
            Assert.AreEqual(GameCrashCause.GpuDriver, Why(c, Other("GPU live dump", Now.AddMinutes(2))).Cause);
            Assert.AreEqual(GameCrashCause.Unknown, Why(c, Other("GPU", Now.AddMinutes(-20))).Cause, "too long before");
            Assert.AreEqual(GameCrashCause.UnstableRam, Why(c, Other("Hardware", Now.AddMinutes(-3))).Cause, "a WHEA error");
            Assert.AreEqual(GameCrashCause.Unknown, Why(c, Other("Disk", Now)).Cause);
            // The GPU before RAM when both are there; the driver's own DLL before either.
            Assert.AreEqual(GameCrashCause.GpuDriver, Why(c, Other("Hardware", Now), Other("GPU", Now)).Cause);
            Assert.AreEqual("NVIDIA", Why(Crash("nvwgf2umx.dll"), Other("Hardware", Now)).GpuMaker);
        }

        [TestMethod]
        public void AFailedMemoryTestMakesAccessViolationsUnstableRam()
        {
            Assert.AreEqual(GameCrashCause.UnstableRam, GameCrashes.Diagnose(Crash("client.dll", 0xC0000005), null, true).Cause);
            Assert.AreEqual(GameCrashCause.UnstableRam, GameCrashes.Diagnose(Crash("ntdll.dll", 0xC0000374), null, true).Cause, "heap corruption");
            Assert.AreEqual(GameCrashCause.Unknown, GameCrashes.Diagnose(Crash("client.dll", 0xC0000005), null, false).Cause);
            Assert.AreEqual(GameCrashCause.Unknown, GameCrashes.Diagnose(Crash("tier0.dll", 0x80000003), null, true).Cause, "a breakpoint isn't bad memory");
            Assert.AreEqual(GameCrashCause.GpuDriver, GameCrashes.Diagnose(Crash("nvwgf2umx.dll"), null, true).Cause);
        }

        [TestMethod]
        public void OutOfMemoryAndOverlays()
        {
            Assert.AreEqual(GameCrashCause.OutOfMemory, Why(Crash("KERNELBASE.dll", 0xC0000017)).Cause);
            Assert.AreEqual(GameCrashCause.OutOfMemory, Why(Crash("client.dll", 0xC000012D)).Cause);
            var steam = Why(Crash("GameOverlayRenderer64.dll"));
            Assert.AreEqual(GameCrashCause.Overlay, steam.Cause);
            Assert.AreEqual("Steam overlay", steam.Label);
            Assert.AreEqual("Discord overlay", Why(Crash("DiscordHook64.dll")).Label);
            Assert.AreEqual("RivaTuner overlay", Why(Crash("RTSSHooks64.dll")).Label);
            Assert.AreEqual("OBS game capture", Why(Crash("graphics-hook64.dll")).Label);
            Assert.AreEqual("NVIDIA overlay", Why(Crash("nvspcap64.dll")).Label);
            Assert.AreEqual(GameCrashCause.GpuDriver, Why(Crash("GameOverlayRenderer64.dll"), Other("GPU", Now)).Cause, "a GPU error at the same time comes first");
        }

        [TestMethod]
        public void OtherwiseTheCauseIsUnknown()
        {
            var d = Why(Crash("client.dll", 0xC0000005));
            Assert.AreEqual(GameCrashCause.Unknown, d.Cause);
            Assert.AreEqual("Unknown cause", d.Label);
            Assert.AreEqual("Crashed in client.dll (0xC0000005).", d.Detail);
            Assert.AreEqual("Stopped responding.", Why(GameCrashes.FromEvent(Hang(Now), Cs2)).Detail);
            Assert.AreEqual(GameCrashCause.GpuDriver, Why(GameCrashes.FromEvent(Hang(Now), Cs2), Other("GPU", Now)).Cause, "a freeze with a GPU hang");
        }

        [TestMethod]
        public void ABlueScreenOrResetTheSameDayPutsThePcFirst()
        {
            var c = Crash("client.dll", 0xC0000005, Now);
            var d = Why(c, Other("BSOD", Now.AddHours(-20)));
            Assert.AreEqual(GameCrashCause.PcCrashes, d.Cause);
            Assert.AreEqual("PC crashes", d.Label);
            var reset = new CrashEvent { Time = Now.AddHours(5), Category = "Shutdown", Source = "Microsoft-Windows-Kernel-Power", Summary = "Hard reset or power loss", Severity = 2 };
            Assert.AreEqual(GameCrashCause.PcCrashes, Why(c, reset).Cause, "a hard reset later that day");
            Assert.AreEqual(GameCrashCause.Unknown, Why(c, Other("BSOD", Now.AddDays(-2))).Cause, "two days before");
            Assert.AreEqual(GameCrashCause.Unknown, Why(c, Other("Shutdown", Now)).Cause, "a planned shutdown");
            Assert.AreEqual(GameCrashCause.GpuDriver, Why(c, Other("BSOD", Now), Other("GPU", Now)).Cause, "a GPU error at the same time comes first");
            Assert.AreEqual(GameCrashCause.Overlay, Why(Crash("DiscordHook64.dll"), Other("BSOD", Now)).Cause, "so does the overlay it crashed in");

            var events = new List<CrashEvent> { AppError(Now.AddDays(-1)), Other("BSOD", Now.AddDays(-1).AddHours(2)) };
            var f = GameCrashes.Findings(GameCrashes.Find(events, Cs2, DateTime.MinValue), events, Cs2, "NVIDIA", false).Single();
            Assert.AreEqual("PC crashes", f.Title);
            Assert.AreEqual("Fix the PC's blue screens and resets first.", f.Steps[0]);
            CollectionAssert.AreEqual(new[] { PageIds.Crashes, "steam://validate/730" }, f.Actions.Select(a => a.Target).ToArray());
        }

        // ---- findings and buttons ----

        [TestMethod]
        public void EachCauseIsAFindingWithStepsAndButtons()
        {
            var events = new List<CrashEvent>
            {
                AppError(Now.AddDays(-1), "nvwgf2umx.dll"), AppError(Now.AddDays(-2), "nvwgf2umx.dll"),
                AppError(Now.AddDays(-3), "client.dll"), AppError(Now.AddDays(-4), "GameOverlayRenderer64.dll"),
                AppError(Now.AddDays(-5), "engine2.dll"), Other("Hardware", Now.AddDays(-5)),
            };
            var crashes = GameCrashes.Find(events, Cs2, DateTime.MinValue);
            var f = GameCrashes.Findings(crashes, events, Cs2, "AMD", false);
            CollectionAssert.AreEqual(new[] { "GPU driver", "Unstable RAM", "Steam overlay", "Unknown cause" }, f.Select(x => x.Title).ToArray(),
                "the commonest first, then the easiest to act on");
            Assert.IsTrue(f.All(x => x.Area == "Games"));

            var gpu = f[0];
            Assert.AreEqual(2, gpu.Level);
            Assert.AreEqual("Crashed in the NVIDIA driver (nvwgf2umx.dll).", gpu.Detail, "the same reason once");
            CollectionAssert.AreEqual(new[] { LinkTable.GpuDriver("NVIDIA").Url, LinkTable.Ddu.Url, "tests/memory" }, gpu.Actions.Select(a => a.Target).ToArray(),
                "the driver of the maker it crashed in, not the PC's main GPU");

            var ram = f[1];
            Assert.AreEqual(3, ram.Level);
            CollectionAssert.AreEqual(new[] { "tests/memory", LinkTable.MemTest86Plus.Url }, ram.Actions.Select(a => a.Target).ToArray());

            Assert.AreEqual("Turn off the Steam overlay.", f[2].Steps[0]);
            Assert.AreEqual(0, f[2].Actions.Count);

            var unknown = f[3];
            Assert.AreEqual("Verify the game files in Steam.", unknown.Steps[0]);
            Assert.AreEqual("Verify game files", unknown.Actions[0].Label);
            Assert.AreEqual("steam://validate/730", unknown.Actions[0].Target);
            Assert.AreEqual(ActionKind.OpenUrl, unknown.Actions[0].Kind);
            Assert.AreEqual(LinkTable.GpuDriver("AMD").Url, unknown.Actions[1].Target);

            var links = LinkTable.All.Select(l => l.Url).ToList();
            foreach (var x in f)
            {
                Assert.IsTrue(x.Steps.Count >= 2, x.Title);
                foreach (var s in x.Steps) Assert.IsTrue(char.IsUpper(s[0]) && s.EndsWith(".") && s.Length <= 120, x.Title + ": " + s);
                foreach (var a in x.Actions)
                {
                    Assert.IsTrue(a.Label.Split(' ').Length <= 3, a.Label);
                    if (a.Kind == ActionKind.OpenUrl)
                        Assert.IsTrue(links.Contains(a.Target) || LinkTable.CanOpen(a.Target) && !a.Target.StartsWith("https"), a.Target);
                    if (a.Kind == ActionKind.OpenPage) Assert.IsTrue(PageIds.All.Contains(a.Target), a.Target);
                }
            }
        }

        [TestMethod]
        public void TheOverviewSaysHowManyAndTheLikeliestCause()
        {
            var events = new List<CrashEvent> { AppError(Now.AddDays(-1), "nvwgf2umx.dll"), AppError(Now.AddDays(-3), "nvwgf2umx.dll"), AppError(Now.AddDays(-2), "client.dll") };
            var crashes = GameCrashes.Find(events, Cs2, DateTime.MinValue);
            var f = GameCrashes.Overview(Cs2, crashes, events, "NVIDIA", Now);
            Assert.AreEqual("3 CS2 crashes", f.Title);
            Assert.AreEqual(2, f.Level);
            Assert.AreEqual("Games", f.Area);
            Assert.AreEqual("Likely cause: GPU driver. Last: Dec 5.", f.Detail);
            Assert.AreEqual("Show crashes", f.Actions[0].Label);
            Assert.AreEqual(ActionKind.OpenPage, f.Actions[0].Kind);
            Assert.AreEqual("games/crashes", f.Actions[0].Target);
            Assert.IsTrue(PageIds.All.Contains(f.Actions[0].Target));
            Assert.IsTrue(f.Actions.Count <= 4);
            Assert.IsTrue(f.Steps.Count >= 2);

            var one = GameCrashes.Find(new[] { AppError(Now.AddDays(-1)) }, Cs2, DateTime.MinValue);
            var u = GameCrashes.Overview(Cs2, one, null, null, Now);
            Assert.AreEqual("1 CS2 crash", u.Title);
            Assert.AreEqual("Cause unknown. Last: Dec 5.", u.Detail);
            Assert.IsTrue(u.Actions.Any(a => a.Target == "steam://validate/730"));
            Assert.IsNull(GameCrashes.Overview(Cs2, new List<GameCrash>(), null, null, Now));
        }

        [TestMethod]
        public void TheOverviewWarnsOnlyAboutCrashesInTheRange()
        {
            var x = new FindingInputs { Now = Now, BiosDate = Now.AddMonths(-2), Since = Now.AddDays(-7) };
            x.Events.Add(AppError(Now.AddDays(-2), id: Id1));
            x.Events.Add(Report(Now.AddDays(-2), id: Id1));
            x.Events.Add(AppError(Now.AddDays(-30)));
            var games = FindingRules.Evaluate(x).Where(f => f.Area == "Games").ToList();
            Assert.AreEqual(1, games.Count);
            Assert.AreEqual("1 CS2 crash", games[0].Title);
            Assert.AreEqual(2, games[0].Level);

            x.Since = Now.AddDays(-1);
            Assert.IsFalse(FindingRules.Evaluate(x).Any(f => f.Area == "Games"), "no crash, no line: good news isn't listed");
        }

        [TestMethod]
        public void TheTabsWordsAndRows()
        {
            Assert.AreEqual("None", GameCrashes.CountText(0));
            Assert.AreEqual("1 crash", GameCrashes.CountText(1));
            Assert.AreEqual("3 crashes", GameCrashes.CountText(3));
            Assert.AreEqual("Last: 2 days", GameCrashes.LastText(Now.AddDays(-2), Now).Replace(" ago", ""));
            Assert.AreEqual("Last: 5 hours ago", GameCrashes.LastText(Now.AddHours(-5), Now));

            var events = new List<CrashEvent> { AppError(new DateTime(2026, 12, 5, 21, 14, 0), "nvwgf2umx.dll"), Hang(new DateTime(2025, 11, 2, 8, 5, 0)) };
            var rows = GameCrashes.Rows(GameCrashes.Find(events, Cs2, DateTime.MinValue), events, false, Now);
            Assert.AreEqual("Dec 5, 21:14", rows[0].When);
            Assert.AreEqual("GPU driver", rows[0].Cause);
            Assert.AreEqual("Dec 5, 21:14: GPU driver", rows[0].ToString(), "what a screen reader says");
            StringAssert.Contains(rows[0].Detail, "cs2.exe crashed in nvwgf2umx.dll (0xc0000005)");
            Assert.AreEqual("Nov 2, 2025, 08:05", rows[1].When);
            Assert.AreEqual("Froze: Unknown cause", rows[1].Cause);
        }

        [TestMethod]
        public void TheReportHasAGamesSection()
        {
            var t = Now.AddDays(-1);
            var dump = DumpEvent(t, GameCrashes.GameDumpSource, @"C:\game\cs2_2026_1205_120000_0_accessviolation.mdmp", "nvwgf2umx.dll");
            var report = HealthReport.Build(new ReportInput { Created = Now, Range = TimeRange.Parse("7d"), Events = new List<CrashEvent> { dump, AppError(Now.AddDays(-60)) } });
            StringAssert.Contains(report, "GAMES");
            StringAssert.Contains(report, "Counter-Strike 2: 1 crash" + Environment.NewLine);
            StringAssert.Contains(report, t.ToString("yyyy-MM-dd HH:mm") + "  GPU driver: Crashed in the NVIDIA driver (nvwgf2umx.dll).");
            StringAssert.Contains(report, "      " + @"C:\game\cs2_2026_1205_120000_0_accessviolation.mdmp");

            var none = HealthReport.Build(new ReportInput { Created = Now });
            StringAssert.Contains(none, "Counter-Strike 2: no crashes");
        }

        // ---- the files ----

        [TestMethod]
        public void FindsTheGamesAndSteamsCrashDumps()
        {
            using (var steam = new FakeSteam(secondLibrary: true))
            {
                var game = Games.Cs2.Find();
                string bin = Path.Combine(game.Folder, game.Profile.ExeFolder), dumps = Path.Combine(steam.Root, "dumps");
                Directory.CreateDirectory(dumps);
                uint stamp = (uint)new DateTimeOffset(Now.AddDays(-1)).ToUnixTimeSeconds();
                File.WriteAllBytes(Path.Combine(bin, "cs2_2026_1205_120000_0_accessviolation.mdmp"), Cs2Dump(stamp, "nvwgf2umx.dll"));
                File.WriteAllBytes(Path.Combine(dumps, "crash_cs2.exe_20261205120000_1.dmp"), Cs2Dump(stamp + 1, "nvwgf2umx.dll"));
                File.WriteAllBytes(Path.Combine(dumps, "assert_steam.exe_20261205120000_1.dmp"), Cs2Dump(stamp, exe: "steam.exe"));
                File.WriteAllBytes(Path.Combine(dumps, "crash_cs2.exe_20261205120500_1.dmp"), Encoding.ASCII.GetBytes("not a dump"));

                var mine = GameCrashFiles.Dumps(Cs2, bin, "cs2_*.mdmp", GameCrashes.GameDumpSource, DateTime.MinValue);
                Assert.AreEqual(1, mine.Count);
                Assert.AreEqual("cs2.exe crashed in nvwgf2umx.dll (0xc0000005)", mine[0].Summary);
                Assert.AreEqual(GameCrashes.GameDumpSource, mine[0].Source);
                var steams = GameCrashFiles.Dumps(Cs2, dumps, "crash_cs2.exe_*.dmp", GameCrashes.SteamDumpSource, DateTime.MinValue);
                Assert.AreEqual(1, steams.Count, "a broken file is skipped");
                Assert.AreEqual(0, GameCrashFiles.Dumps(Cs2, bin, "cs2_*.mdmp", GameCrashes.GameDumpSource, DateTime.Now.AddMinutes(1)).Count, "older than the range");
                Assert.AreEqual(0, GameCrashFiles.Dumps(Cs2, Path.Combine(bin, "missing"), "*.mdmp", GameCrashes.GameDumpSource, DateTime.MinValue).Count);

                // The scan finds both and counts the crash once.
                var events = new List<CrashEvent>();
                GameCrashFiles.AddTo(events, DateTime.MinValue);
                var crashes = GameCrashes.Find(events, Cs2, DateTime.MinValue);
                Assert.AreEqual(1, crashes.Count);
                Assert.AreEqual(2, crashes[0].Files.Count);
                Assert.AreEqual(GameCrashCause.GpuDriver, GameCrashes.Diagnose(crashes[0], events, false).Cause);
            }
        }

        [TestMethod]
        public void FindsTheGamesErrorReports()
        {
            string root = Path.Combine(Path.GetTempPath(), "iic-wer-" + Guid.NewGuid().ToString("N"));
            try
            {
                var crash = Path.Combine(root, "AppCrash_cs2.exe_6121ea0c124b6d32dd97ae06428a1897fbc63_41d93c54_57ea5522");
                var other = Path.Combine(root, "AppCrash_cs2.exe.bak_1");
                var empty = Path.Combine(root, "AppHang_cs2.exe_2");
                foreach (var d in new[] { crash, other, empty }) Directory.CreateDirectory(d);
                File.WriteAllLines(Path.Combine(crash, "Report.wer"), CrashReport, Encoding.Unicode);   // Windows writes UTF-16
                File.WriteAllLines(Path.Combine(other, "Report.wer"), CrashReport.Select(l => l.Replace("=cs2.exe", "=cs2.exe.bak")), Encoding.Unicode);
                var found = GameCrashFiles.Reports(Cs2, new[] { root, Path.Combine(root, "missing") }, DateTime.MinValue);
                Assert.AreEqual(1, found.Count);
                Assert.AreEqual(crash, found[0].Files[0]);
                Assert.AreEqual(Id1, found[0].ReportId);
                Assert.AreEqual(0, GameCrashFiles.Reports(Cs2, new[] { root }, DateTime.MaxValue).Count, "older than the range");
            }
            finally { try { Directory.Delete(root, true); } catch { } }
        }
    }
}
