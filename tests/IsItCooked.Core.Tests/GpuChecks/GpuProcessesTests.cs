// SPDX-License-Identifier: GPL-3.0-or-later
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace IsItCooked.Tests
{
    [TestClass]
    public class GpuProcessesTests
    {
        const int Self = 500;

        static readonly Dictionary<int, string> Names = new Dictionary<int, string>
        {
            { 100, "cs2.exe" }, { 101, "cs2.exe" }, { 200, "dwm.exe" }, { 300, "steamwebhelper.exe" }, { 4, "System" }, { Self, "IsItCooked.exe" },
        };

        static GpuProcesses New() { return new GpuProcesses(pid => { string n; return Names.TryGetValue(pid, out n) ? n : null; }, Self); }

        static string Inst(int pid, string engine = "3D", int eng = 0)
        {
            return "pid_" + pid + "_luid_0x00000000_0x0000D1B7_phys_0_eng_" + eng + "_engtype_" + engine;
        }

        static KeyValuePair<string, double> U(string instance, double use) { return new KeyValuePair<string, double>(instance, use); }

        [TestMethod]
        public void ReadsTheProcessIdAndEngineFromTheInstanceName()
        {
            Assert.AreEqual(1234, GpuProcesses.Pid("pid_1234_luid_0x00000000_0x0000D1B7_phys_0_eng_0_engtype_3D"));
            Assert.AreEqual(-1, GpuProcesses.Pid("_Total"));
            Assert.AreEqual(-1, GpuProcesses.Pid("pid_x_luid"));
            Assert.AreEqual(-1, GpuProcesses.Pid(null));
            Assert.IsTrue(GpuProcesses.Is3D(Inst(1)));
            Assert.IsFalse(GpuProcesses.Is3D(Inst(1, "VideoDecode")));
            Assert.IsFalse(GpuProcesses.Is3D(null));
        }

        [TestMethod]
        public void SumsThe3DEnginesPerProcess()
        {
            var sums = GpuProcesses.ByProcess(new[]
            {
                U(Inst(100), 40), U(Inst(100, "3D", 1), 15), U(Inst(100, "Copy", 2), 50), U(Inst(300), 120), U(Inst(301), double.NaN), U("_Total", 99),
            });
            Assert.AreEqual(55, sums[100], 1e-9);
            Assert.AreEqual(100, sums[300], 1e-9);   // never above 100 per instance
            Assert.IsFalse(sums.ContainsKey(301));
            Assert.AreEqual(2, sums.Count);
        }

        [TestMethod]
        public void TheGameIsTheProgramWithTheMost3DUseOverTheWholeCheck()
        {
            var p = New();
            Assert.AreEqual("", p.Top);

            // The desktop, this app, the system and idle never count.
            p.Add(new[] { U(Inst(100), 60), U(Inst(200), 90), U(Inst(Self), 95), U(Inst(4), 80), U(Inst(0), 99), U(Inst(300), 5) });
            Assert.AreEqual("cs2.exe", p.Top);

            p.Add(new[] { U(Inst(300), 80) });
            Assert.AreEqual("steamwebhelper.exe", p.Top);

            // Two processes of the same program add up; a process that has gone has no name and is left out.
            p.Add(new[] { U(Inst(101), 30), U(Inst(999), 500) });
            Assert.AreEqual("cs2.exe", p.Top);
        }
    }
}
