// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace IsItCooked
{
    /// <summary>One line of the Games > Checklist tab.</summary>
    public sealed class CheckRow
    {
        /// <summary>Stable id: "gamemode", "hags", "power", "overlays", "rgb", "temps", "memory".</summary>
        public string Id;
        public string Name;
        /// <summary>0 OK, 1 note, 2 warning, 3 problem, -1 not known.</summary>
        public int Level;
        /// <summary>The status in a word: "OK", "Note", "Warning", "Problem", or what is missing ("Not run", "Waiting").</summary>
        public string Status;
        /// <summary>The short fact: "On", "Power saver", "Discord, OBS". Empty when the status says it all.</summary>
        public string Value = "";
        /// <summary>Details for the tooltip, or null.</summary>
        public string Tip;
        /// <summary>The one button, or null.</summary>
        public FindingAction Action;

        public Tone Tone { get { return Levels.ToTone(Level); } }

        public override string ToString() { return Name + ": " + Status + (Value.Length > 0 ? " " + Value : ""); }
    }

    /// <summary>A tool the checklist looks for by process name, and the names it runs under (without ".exe").</summary>
    public sealed class KnownApp
    {
        public KnownApp(string name, params string[] processes) { Name = name; Processes = processes; }
        public string Name { get; }
        public IReadOnlyList<string> Processes { get; }
    }

    public enum MemoryTestState { NotRun, Running, Pass, Fail }

    /// <summary>Everything the checklist looks at. <see cref="GameChecklist.Read"/> fills the PC's part; tests build it by hand.</summary>
    public sealed class ChecklistInputs
    {
        /// <summary>HKCU\Software\Microsoft\GameBar AutoGameModeEnabled: null when not set, <see cref="GameChecklist.Unreadable"/> when it couldn't be read.</summary>
        public int? GameMode;
        /// <summary>HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers HwSchMode: null when not set, <see cref="GameChecklist.Unreadable"/> when it couldn't be read.</summary>
        public int? GpuScheduling;
        /// <summary>The active power plan, or null when it couldn't be read.</summary>
        public Guid? PowerPlan;
        /// <summary>Its name as Windows shows it (in the user's language), or null.</summary>
        public string PowerPlanName;
        public bool OnBattery;
        /// <summary>Running process names, from Windows' process list.</summary>
        public List<string> Processes = new List<string>();
        public PlayTemps Temps = PlayTemps.None;
        public MemoryTestState Memory;
        public long MemoryErrors;
    }

    /// <summary>
    /// The Games > Checklist tab: Windows and PC settings that matter while playing, and what the app saw during a game.
    /// Read only: nothing here changes a setting. <see cref="Evaluate"/> decides (no I/O); <see cref="Read"/> gathers.
    /// Sources for the registry values (checked 2026-12-06): Microsoft's Windows blog says Game Mode is on by default since
    /// the Creators Update (2017); a Microsoft support specialist on Microsoft Q&amp;A gives HwSchMode 2 = on, 1 = off
    /// (2023); the DirectX blog says the scheduler is up to the GPU's driver (WDDM 2.7) and launched off by default (2020).
    /// Neither value is in Microsoft's formal documentation, so anything else reads as "Unknown".
    /// </summary>
    public static class GameChecklist
    {
        public const string GameModeId = "gamemode", GpuSchedulingId = "hags", PowerPlanId = "power", OverlaysId = "overlays",
            RgbId = "rgb", TempsId = "temps", MemoryId = "memory";

        /// <summary>A registry value that was there but couldn't be read as a number.</summary>
        public const int Unreadable = int.MinValue;

        /// <summary>This many overlays (or RGB and monitoring tools) at once is a warning.</summary>
        public const int SeveralAtOnce = 2;

        /// <summary>The same limits as the Overview's Temperatures card and the Hardware tiles (see HardwareSnapshot).</summary>
        public const double CpuWarm = 80, CpuHot = 90, GpuWarm = 80, GpuHot = 88;

        // Windows' own power plans (winnt.h: GUID_TYPICAL_POWER_SAVINGS, GUID_MIN_POWER_SAVINGS, GUID_MAX_POWER_SAVINGS),
        // and Ultimate Performance, which Windows adds on some PCs.
        public static readonly Guid Balanced = new Guid("381b4222-f694-41f0-9685-ff5bb260df2e");
        public static readonly Guid HighPerformance = new Guid("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
        public static readonly Guid PowerSaver = new Guid("a1841308-3541-4fab-bc81-f71556f20b4a");
        public static readonly Guid UltimatePerformance = new Guid("e9a42b02-d5df-448d-aa00-03f14749eb61");

        // Windows Settings pages (Microsoft Learn, "Launch the Windows Settings app", checked 2026-12-06).
        public const string GameModeSettings = "ms-settings:gaming-gamemode", GraphicsSettings = "ms-settings:display-advancedgraphics",
            PowerSettings = "ms-settings:powersleep";

        /// <summary>
        /// Overlays: they draw over the game, and several at once can cost frames or crash it. Steam's own overlay
        /// (gameoverlayui) runs with every Steam game, so it isn't listed; neither is AMD's, which lives inside its driver app.
        /// </summary>
        public static readonly IReadOnlyList<KnownApp> Overlays = new[]
        {
            new KnownApp("Discord", "Discord", "DiscordPTB", "DiscordCanary"),
            new KnownApp("NVIDIA overlay", "NVIDIA Overlay", "NVIDIA Share"),
            new KnownApp("Xbox Game Bar", "GameBar", "GameBarFTServer"),
            new KnownApp("RTSS", "RTSS"),
            new KnownApp("OBS", "obs64", "obs32", "obs"),
            new KnownApp("Overwolf", "Overwolf"),
            new KnownApp("Medal", "Medal", "MedalEncoder"),
        };

        /// <summary>
        /// RGB and monitoring tools: each keeps reading sensors or driving lights in the background, and several at once
        /// (above all those that share the motherboard's sensor and lighting chips) can cause stutter.
        /// </summary>
        public static readonly IReadOnlyList<KnownApp> RgbAndMonitoring = new[]
        {
            new KnownApp("iCUE", "iCUE"),
            new KnownApp("Armoury Crate", "ArmouryCrate", "ArmouryCrate.Service", "ArmouryCrate.UserSessionHelper"),
            new KnownApp("ASUS Aura", "LightingService"),
            new KnownApp("SignalRGB", "SignalRgb", "SignalRgbLauncher"),
            new KnownApp("Razer Synapse", "Razer Synapse", "Razer Synapse 3", "Razer Synapse Service", "RazerAppEngine"),
            new KnownApp("G HUB", "lghub", "lghub_agent", "lghub_system_tray"),
            new KnownApp("Logitech Gaming Software", "LCore"),
            new KnownApp("SteelSeries GG", "SteelSeriesGG", "SteelSeriesEngine"),
            new KnownApp("NZXT CAM", "NZXT CAM"),
            new KnownApp("L-Connect", "L-Connect", "L-Connect 3", "L-Connect-Service"),
            new KnownApp("MSI Center", "MSI Center", "MSI.CentralServer"),
            new KnownApp("OpenRGB", "OpenRGB"),
            new KnownApp("HWiNFO", "HWiNFO64", "HWiNFO32", "HWiNFO"),
            new KnownApp("MSI Afterburner", "MSIAfterburner"),
            new KnownApp("HWMonitor", "HWMonitor", "HWMonitor_x64", "HWMonitorPro"),
            new KnownApp("AIDA64", "aida64"),
            new KnownApp("Fan Control", "FanControl"),
            new KnownApp("Libre Hardware Monitor", "LibreHardwareMonitor"),
            new KnownApp("Open Hardware Monitor", "OpenHardwareMonitor"),
        };

        /// <summary>The rows, always in the same order.</summary>
        public static List<CheckRow> Evaluate(ChecklistInputs x)
        {
            x = x ?? new ChecklistInputs();
            return new List<CheckRow>
            {
                GameMode(x.GameMode),
                GpuScheduling(x.GpuScheduling),
                PowerPlan(x.PowerPlan, x.PowerPlanName, x.OnBattery),
                Tools(OverlaysId, "Overlays", Running(x.Processes, Overlays), "Several at once can cost frames or crash the game."),
                Tools(RgbId, "RGB & monitoring", Running(x.Processes, RgbAndMonitoring), "Several at once can cause stutter."),
                Temps(x.Temps),
                Memory(x.Memory, x.MemoryErrors),
            };
        }

        public static CheckRow GameMode(int? value)
        {
            var row = Row(GameModeId, "Game Mode", Settings(GameModeSettings));
            if (value == null) return Known(row, 0, "On", "Not set: Windows' default");
            if (value == 1) return Known(row, 0, "On", null);
            if (value == 0) return Known(row, 1, "Off", "When on, Windows puts the game first.");
            return Unknown(row, value);
        }

        /// <summary>Said as found: either works, so it's never a warning.</summary>
        public static CheckRow GpuScheduling(int? value)
        {
            const string name = "Hardware-accelerated GPU scheduling";
            var row = Row(GpuSchedulingId, "GPU scheduling", Settings(GraphicsSettings));
            if (value == null) return Known(row, 0, "Default", name + ". Not set: Windows and the graphics driver decide.");
            if (value == 2) return Known(row, 0, "On", name);
            if (value == 1) return Known(row, 0, "Off", name);
            return Unknown(row, value);
        }

        public static CheckRow PowerPlan(Guid? plan, string name, bool onBattery)
        {
            var row = Row(PowerPlanId, "Power plan", Settings(PowerSettings));
            if (plan == null) return Unknown(row, null);
            string shown = string.IsNullOrWhiteSpace(name) ? PlanName(plan.Value) : name.Trim();
            string tip = plan.Value.ToString();
            int level = plan.Value == PowerSaver ? 2 : 0;
            if (onBattery)
            {
                level = 2;
                shown += ", on battery";
                tip = "Graphics cards run much slower without the charger.\n" + tip;
            }
            return Known(row, level, shown, tip);
        }

        /// <summary>Windows' name for its own plans, for when the name couldn't be read.</summary>
        public static string PlanName(Guid plan)
        {
            if (plan == Balanced) return "Balanced";
            if (plan == HighPerformance) return "High performance";
            if (plan == PowerSaver) return "Power saver";
            if (plan == UltimatePerformance) return "Ultimate Performance";
            return "Custom";
        }

        static CheckRow Tools(string id, string name, List<string> running, string several)
        {
            var row = Row(id, name, null);
            if (running.Count == 0) return Known(row, 0, "None", null);
            return Known(row, running.Count >= SeveralAtOnce ? 2 : 0, string.Join(", ", running), running.Count >= SeveralAtOnce ? several : null);
        }

        /// <summary>The known apps among the running processes, once each, in list order. Names only; ".exe" and case don't matter.</summary>
        public static List<string> Running(IEnumerable<string> processes, IEnumerable<KnownApp> apps)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in processes ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(p)) continue;
                string n = p.Trim();
                if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
                names.Add(n);
            }
            return (apps ?? Enumerable.Empty<KnownApp>()).Where(a => a.Processes.Any(names.Contains)).Select(a => a.Name).ToList();
        }

        public static CheckRow Temps(PlayTemps t)
        {
            var row = Row(TempsId, "Hottest in game", FindingAction.Page("GPU check", PageIds.GpuCheck));
            t = t ?? PlayTemps.None;
            if (!t.Seen) { row.Level = Levels.Unknown; row.Status = "Waiting"; row.Tip = "Keep this page open while you play."; return row; }
            if (!t.Cpu.HasValue && !t.Gpu.HasValue) { row.Level = Levels.Unknown; row.Status = "No data"; row.Tip = "No temperature sensors"; return row; }
            // Judged in whole degrees, as shown: "90°" is never just a warning.
            int level = 0;
            var parts = new List<string>();
            if (t.Cpu.HasValue) { double c = Math.Round(t.Cpu.Value); parts.Add("CPU " + Degrees(c)); level = Math.Max(level, TempLevel(c, CpuWarm, CpuHot)); }
            if (t.Gpu.HasValue) { double c = Math.Round(t.Gpu.Value); parts.Add("GPU " + Degrees(c)); level = Math.Max(level, TempLevel(c, GpuWarm, GpuHot)); }
            return Known(row, level, string.Join(" · ", parts), "Highest while the game ran, since the app opened. Run a GPU check while you play.");
        }

        /// <summary>0 below warm, 2 from warm, 3 from hot: the Overview's rule.</summary>
        public static int TempLevel(double celsius, double warm, double hot) { return celsius >= hot ? 3 : celsius >= warm ? 2 : 0; }

        static string Degrees(double c) { return c.ToString("0", CultureInfo.InvariantCulture) + "°"; }

        public static CheckRow Memory(MemoryTestState state, long errors)
        {
            var row = Row(MemoryId, "Memory test", FindingAction.Page("Open", PageIds.Tests + "/memory"));
            string count = Dates.Count(errors, "error");
            switch (state)
            {
                case MemoryTestState.Pass: return Known(row, 0, "PASS", null);
                case MemoryTestState.Fail: return Known(row, 3, "FAIL, " + count, null);
                case MemoryTestState.Running:
                    if (errors > 0) return Known(row, 3, "FAIL, " + count, "Still running");
                    row.Level = Levels.Unknown; row.Status = "Running"; return row;
                default: row.Level = Levels.Unknown; row.Status = "Not run"; return row;
            }
        }

        /// <summary>The state of the last memory test this session. A test that ended before testing anything counts as not run.</summary>
        public static MemoryTestState MemoryState(bool started, bool running, long errors, int passes)
        {
            if (!started) return MemoryTestState.NotRun;
            if (running) return MemoryTestState.Running;
            if (errors > 0) return MemoryTestState.Fail;
            return passes > 0 ? MemoryTestState.Pass : MemoryTestState.NotRun;
        }

        static CheckRow Row(string id, string name, FindingAction action) { return new CheckRow { Id = id, Name = name, Action = action }; }

        static FindingAction Settings(string page) { return new FindingAction("Settings", ActionKind.OpenUrl, page); }

        static CheckRow Known(CheckRow row, int level, string value, string tip)
        {
            row.Level = level; row.Status = Levels.Word(level); row.Value = value ?? ""; row.Tip = tip;
            return row;
        }

        static CheckRow Unknown(CheckRow row, int? value)
        {
            row.Level = Levels.Unknown; row.Status = "Unknown";
            row.Tip = value == null || value == Unreadable ? "Couldn't read" : "Value " + value.Value.ToString(CultureInfo.InvariantCulture);
            return row;
        }

        // ---- Reading the PC. Read only: registry keys open for reading, the power plan through Windows' power API, and
        // the process list by name (no process is opened). Never throws: what can't be read stays unknown.

        /// <summary>The PC's part of the inputs. The App adds the temperatures and the memory test.</summary>
        public static ChecklistInputs Read()
        {
            var x = new ChecklistInputs();
            x.GameMode = Dword(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
            x.GpuScheduling = Dword(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode");
            try { x.PowerPlan = ActivePlan(); } catch { }
            try { if (x.PowerPlan.HasValue) x.PowerPlanName = PlanFriendlyName(x.PowerPlan.Value); } catch { }
            try { x.OnBattery = PowerSource.OnBattery(); } catch { }
            x.Processes = ProcessNames();
            return x;
        }

        /// <summary>A DWORD value: null when the key or value isn't there, <see cref="Unreadable"/> when it isn't a number.</summary>
        static int? Dword(RegistryKey hive, string path, string name)
        {
            try
            {
                using (var key = hive.OpenSubKey(path, false))
                {
                    if (key == null) return null;
                    object v = key.GetValue(name);
                    if (v == null) return null;
                    if (v is int) return (int)v;
                    int n;
                    return v is string && int.TryParse((string)v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : Unreadable;
                }
            }
            catch { return Unreadable; }
        }

        /// <summary>Names from Windows' process list. Each Process is disposed; none is opened.</summary>
        static List<string> ProcessNames()
        {
            var names = new List<string>();
            Process[] all = null;
            try
            {
                all = Process.GetProcesses();
                foreach (var p in all) { try { names.Add(p.ProcessName); } catch { } }
            }
            catch { }
            finally { if (all != null) foreach (var p in all) p.Dispose(); }
            return names;
        }

        [DllImport("powrprof.dll")] static extern uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);
        [DllImport("powrprof.dll")]
        static extern uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroupGuid, IntPtr settingGuid, byte[] buffer, ref uint size);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr mem);

        static Guid? ActivePlan()
        {
            IntPtr p;
            if (PowerGetActiveScheme(IntPtr.Zero, out p) != 0 || p == IntPtr.Zero) return null;
            try { return (Guid)Marshal.PtrToStructure(p, typeof(Guid)); }
            finally { LocalFree(p); }
        }

        static string PlanFriendlyName(Guid plan)
        {
            uint size = 0;
            if (PowerReadFriendlyName(IntPtr.Zero, ref plan, IntPtr.Zero, IntPtr.Zero, null, ref size) != 0 || size == 0 || size > 4096) return null;
            var buffer = new byte[size];
            if (PowerReadFriendlyName(IntPtr.Zero, ref plan, IntPtr.Zero, IntPtr.Zero, buffer, ref size) != 0) return null;
            string s = System.Text.Encoding.Unicode.GetString(buffer).TrimEnd('\0').Trim();
            return s.Length == 0 || s.StartsWith("@") ? null : s;   // "@powrprof.dll,-14": a name Windows didn't look up
        }
    }
}
