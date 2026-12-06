// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace IsItCooked
{
    static class Program
    {
        [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);

        /// <summary>Sensor DLLs are embedded in the exe (resource "lib.&lt;name&gt;.dll") so the app can be shared as one file.</summary>
        static System.Reflection.Assembly ResolveEmbedded(object sender, ResolveEventArgs e)
        {
            string name = new System.Reflection.AssemblyName(e.Name).Name;
            using (var s = typeof(Program).Assembly.GetManifestResourceStream("lib." + name + ".dll"))
            {
                if (s == null) return null;
                var buf = new byte[s.Length]; s.Read(buf, 0, buf.Length);
                return System.Reflection.Assembly.Load(buf);
            }
        }

        [STAThread]
        static int Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveEmbedded;
            if (args.Length > 0) { AttachConsole(-1); return Cli(args); }
#if !CLI
            Updater.CleanUp();
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Application.SetCompatibleTextRenderingDefault(false);
            System.Windows.Forms.Application.Run(new MainForm());
#endif
            return 0;
        }

        static int Arg(string[] a, string name, int def)
        {
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? int.Parse(a[i + 1]) : def;
        }

        static int Cli(string[] a)
        {
            Action<string> log = s => Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "  " + s);
            switch (a[0].ToLowerInvariant())
            {
                case "--dump":
                    var files = a.Length > 1 ? new[] { a[1] } : Directory.GetFiles(@"C:\Windows\Minidump", "*.dmp");
                    foreach (var p in files) Console.WriteLine(DumpAnalyzer.Format(DumpAnalyzer.Analyze(p)));
                    return 0;
                case "--events":
                    foreach (var e in EventScanner.Scan(Arg(a, "--events", 90)))
                        Console.WriteLine("{0:yyyy-MM-dd HH:mm:ss}  {1,-14} {2,-8} {3}", e.Time, e.Category, e.Severity == 2 ? "CRIT" : e.Severity == 1 ? "warn" : "", e.Summary);
                    return 0;
                case "--report":
                    Console.WriteLine(SystemInfo.Inventory());
                    var ev = EventScanner.Scan(365);
                    var dumps = Directory.Exists(@"C:\Windows\Minidump") ? Directory.GetFiles(@"C:\Windows\Minidump", "*.dmp").Select(DumpAnalyzer.Analyze).ToList() : new System.Collections.Generic.List<DumpInfo>();
                    foreach (var f in SystemInfo.Findings(ev, Drives.List(), dumps))
                        Console.WriteLine("[{0,-7}] {1,-9} {2}{3}", f.Icon, f.Area, f.Title, string.IsNullOrEmpty(f.Detail) ? "" : Environment.NewLine + "                    " + f.Detail);
                    return 0;
                case "--drives":
                    foreach (var r in Drives.List())
                        Console.WriteLine("{0} {1,-10} {2,7:0.0}/{3,7:0.0} GB free | {4} | {5} | {6} | temp {7} wear {8} POH {9} err {10} | normal apps can write: {11}",
                            r.Letter, r.Label, r.FreeGB, r.SizeGB, r.Disk, r.Kind, r.Health, r.Temp, r.Wear, r.PowerOnHours, r.Errors, r.UserWrite);
                    return 0;
                case "--sensors":
                    using (var hub = new SensorHub())
                    {
                        Thread.Sleep(1200);
                        foreach (var r in hub.Read()) Console.WriteLine("{0,-28} {1,-40} {2}", r.Group, r.Name, r.Value);
                        Console.WriteLine(hub.HwInfoStatus);
                    }
                    return 0;
                case "--hw":
                    using (var hw = new HwMonitor())
                    {
                        hw.Update(); Thread.Sleep(1200);
                        foreach (var r in hw.Update()) Console.WriteLine("{0,-8} {1,-34} {2,-12} {3,-34} {4}", r.Category, r.Device, r.Type, r.Name, r.Fmt(r.Value));
                        Console.WriteLine("LHM={0} CpuSensors={1} PawnIO={2}  {3} {4}", hw.LhmOk, hw.CpuSensorsOk, hw.PawnIoInstalled, hw.Status, hw.Missing);
                    }
                    return 0;
                case "--update-check":     // what GitHub's latest release is, and whether it is newer than this build
                case "--update-download":  // also download and verify that release's file (never runs it); used to test Updater.cs
                    var latest = Updater.Latest();
                    Console.WriteLine("This build:  {0} ({1})", Updater.Current, Updater.IsInstalled ? "installed" : "portable");
                    Console.WriteLine("Latest:      {0}  {1}", latest.Tag, latest.PageUrl);
                    Console.WriteLine("File:        {0}  {1:N0} bytes  sha256={2}", latest.AssetName, latest.Size, latest.Sha256 ?? "(none)");
                    Console.WriteLine("Source:      {0}", latest.AssetUrl ?? "(none: not offered or not trusted)");
                    Console.WriteLine("Result:      {0}", latest.Version > Updater.Current ? "update available" : "up to date");
                    if (a[0].ToLowerInvariant() == "--update-check") return 0;
                    var file = Updater.Download(latest, log, pct => { });
                    Console.WriteLine(file ?? "FAILED");
                    return file == null ? 2 : 0;
                case "--get-pawnio":   // download + signature check only (never runs it); used to test PawnIo.cs
                    var got = PawnIo.Download(a.Length > 1 ? a[1] : null, log);
                    Console.WriteLine(got ?? "FAILED");
                    return got == null ? 2 : 0;
                case "--cpu":
                    var ct = new CpuTest { Log = log, DurationSeconds = Arg(a, "--cpu", 60) };
                    if (a.Contains("--cycle")) { ct.CycleCores = true; ct.SecondsPerCore = Arg(a, "--cycle", 20); }
                    ct.Run();
                    return ct.Errors == 0 ? 0 : 2;
                case "--mem":
                    var mt = new MemTest { Log = log, SizeMB = Arg(a, "--mem", 2048), Passes = Arg(a, "--passes", 1) };
                    mt.Run();
                    return mt.Errors == 0 ? 0 : 2;
                case "--disk":
                    var dt = new DiskTest { Log = log, Root = a[1].TrimEnd('\\') + "\\", SizeMB = Arg(a, "--size", 2048) };
                    dt.Run();
                    return dt.Errors == 0 ? 0 : 2;
                default:
                    Console.WriteLine("IsItCooked CLI: --report | --events [days] | --dump [file] | --drives | --sensors | --cpu <sec> [--cycle <secPerCore>] | --mem <MB> [--passes N] | --disk <X:> [--size MB] | --update-check | --update-download");
                    return 1;
            }
        }
    }
}
