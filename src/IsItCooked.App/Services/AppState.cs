// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace IsItCooked.Services
{
    /// <summary>
    /// What all the pages share: the last scan, the time range, the status line, and the sensor, update and stability-test
    /// services. Slow work runs on background threads; results are swapped in on the UI thread and announced with events.
    /// </summary>
    public sealed class AppState : ObservableObject
    {
        public static AppState Current { get; } = new AppState();

        AppState()
        {
            try { IsAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { }
        }

        public bool IsAdmin { get; }

        string status = "";
        /// <summary>The line at the bottom of the sidebar: work in progress and messages. Empty when there's nothing to say.</summary>
        public string Status { get { return status; } set { SetProperty(ref status, value); } }

        // ---- the last scan: each list is replaced as a whole, on the UI thread ----
        public string Inventory { get; private set; } = "";
        /// <summary>The findings for the current range.</summary>
        public List<Finding> Findings { get; private set; } = new List<Finding>();
        public List<CrashEvent> Events { get; private set; } = new List<CrashEvent>();
        public List<DumpInfo> Dumps { get; private set; } = new List<DumpInfo>();
        public List<DriveRow> Drives { get; private set; } = new List<DriveRow>();
        /// <summary>Driver, BIOS and Windows changes, oldest first.</summary>
        public List<SystemChange> Changes { get; private set; } = new List<SystemChange>();
        /// <summary>The "since" ranges the range pickers offer (GPU driver, Windows upgrade, BIOS update).</summary>
        public List<TimeRange> SinceOptions { get; private set; } = new List<TimeRange>();
        /// <summary>Crashes stopped or started after a change, or null.</summary>
        public Insight Insight { get; private set; }
        /// <summary>The oldest log entry the scan read: how far back "everything" goes.</summary>
        public DateTime OldestData { get; private set; } = DateTime.MaxValue;
        /// <summary>The first entry in Windows' System log: nothing older can be found (see <see cref="EventScanner.LogStart"/>).</summary>
        public DateTime? LogStart { get; private set; }
        public bool HasScanned { get; private set; }
        /// <summary>When the last scan finished.</summary>
        public DateTime ScannedAt { get; private set; }
        FindingInputs inputs;

        bool scanning;
        public bool Scanning { get { return scanning; } private set { SetProperty(ref scanning, value); } }

        /// <summary>After each scan and each change of the range, on the UI thread: everything that depends on them should redraw.</summary>
        public event Action ResultsChanged;
        /// <summary>When the drive list changes (scan or the Drive test's Refresh), on the UI thread.</summary>
        public event Action DrivesChanged;
        /// <summary>Someone asked to see the Crashes &amp; errors rows between these two times (a click on the Overview's timeline).</summary>
        public event Action<DateTime, DateTime> ShowCrashesRequested;
        /// <summary>Someone asked for a page by its id, such as "hardware/cpu" (a link on an Overview card).</summary>
        public event Action<string> OpenPageRequested;

        TimeRange range = AppSettings.Range;
        /// <summary>The range the Overview, Crashes &amp; errors and the report use. Change it with <see cref="SetRange"/>.</summary>
        public TimeRange Range { get { return range; } }

        public DateTime Cutoff { get { return range.Cutoff(DateTime.Now); } }

        /// <summary>Uses <paramref name="r"/> everywhere and remembers it for next time.</summary>
        public void SetRange(TimeRange r)
        {
            if (r == null) return;
            range = r.NeedsResolving && HasScanned ? (r.Resolve(Changes, DateTime.Now) ?? TimeRange.Default) : r;
            AppSettings.Range = r;
            OnPropertyChanged(nameof(Range));
            Recompute();
        }

        /// <summary>Asks the window to open Crashes &amp; errors at these times.</summary>
        public void ShowCrashes(DateTime from, DateTime to) { ShowCrashesRequested?.Invoke(from, to); }

        /// <summary>Asks the window to open a page (and tab) by its id, as in <see cref="PageIds"/>.</summary>
        public void OpenPage(string id) { OpenPageRequested?.Invoke(id); }

        public SensorService Sensors { get; } = new SensorService();
        public UpdateService Updates { get; } = new UpdateService();
        public TestRunner Tests { get; } = new TestRunner();

        // ---- GPU checks (Tests > GPU) ----

        /// <summary>The saved GPU checks, newest first (headers only).</summary>
        public List<GpuCheckInfo> GpuChecks { get; private set; } = new List<GpuCheckInfo>();
        /// <summary>The newest saved check, worked out, or null.</summary>
        public GpuCheckResult LatestGpuCheck { get; private set; }
        /// <summary>After the saved checks change (one saved, pinned, noted or deleted) and are read again, on the UI thread.</summary>
        public event Action GpuChecksChanged;
        /// <summary>Someone asked to see this check, by its file (a click on its marker on the crash timeline).</summary>
        public event Action<string> OpenGpuCheckRequested;

        /// <summary>Reads the saved checks again in the background, then raises <see cref="GpuChecksChanged"/>.</summary>
        public void ReloadGpuChecks()
        {
            List<GpuCheckInfo> list = null;
            GpuCheckResult latest = null;
            Background("Reading GPU checks", () =>
            {
                list = GpuCheckStore.List();
                var newest = list.Count > 0 ? GpuCheckStore.Load(list[0].Path) : null;
                latest = newest != null ? GpuCheck.Analyze(newest) : null;
            }, ok =>
            {
                if (!ok) return;
                GpuChecks = list;
                LatestGpuCheck = latest;
                GpuChecksChanged?.Invoke();
            });
        }

        /// <summary>Opens Tests &gt; GPU at this check.</summary>
        public void OpenGpuCheck(string path)
        {
            OpenPage(PageIds.GpuCheck);
            OpenGpuCheckRequested?.Invoke(path);
        }

        public void Rescan()
        {
            if (Scanning) return;
            Scanning = true;
            string inventory = null;
            List<CrashEvent> events = null; List<DriveRow> drives = null; List<SystemChange> changes = null;
            DateTime? logStart = null;
            FindingInputs found = null;
            var dumps = new List<DumpInfo>();
            Background("Scanning", () =>
            {
                inventory = SystemInfo.Inventory();
                events = EventScanner.Scan(0);   // everything Windows still has: the range can then change without a new scan
                logStart = EventScanner.LogStart;
                try { foreach (var f in Directory.GetFiles(@"C:\Windows\Minidump", "*.dmp")) dumps.Add(DumpAnalyzer.Analyze(f)); }
                catch { if (!IsAdmin) inventory += "Crash dumps: need admin." + Environment.NewLine; }
                drives = IsItCooked.Drives.List();
                found = SystemInfo.Inputs(events, drives, dumps);
                try { changes = ChangeScanner.Scan(DateTime.Now); } catch { changes = new List<SystemChange>(); }
            }, ok =>
            {
                Scanning = false;
                if (!ok) return;
                Inventory = inventory; Events = events; Dumps = dumps; Drives = drives; Changes = changes; inputs = found; HasScanned = true;
                LogStart = logStart;
                ScannedAt = DateTime.Now;
                OldestData = events.Where(e => e.Category != "Info").Select(e => e.Time).Concat(dumps.Select(d => d.CrashTime ?? d.FileTime))
                    .DefaultIfEmpty(DateTime.Now).Min();
                var now = DateTime.Now;
                SinceOptions = ChangeHistory.SinceOptions(changes, now);
                Insight = ChangeInsight.Find(events, dumps, changes, OldestData, now);
                // A saved "since the GPU driver" range is dated now; if that change is gone, fall back to the default.
                if (range.ChangeKey != null)
                {
                    range = TimeRange.Parse(range.Id).Resolve(changes, now) ?? TimeRange.Default;
                    OnPropertyChanged(nameof(Range));
                }
                DrivesChanged?.Invoke();
                Recompute();
            });
        }

        /// <summary>Findings for the current range, from the last scan (nothing is read again).</summary>
        void Recompute()
        {
            if (inputs != null)
            {
                var now = DateTime.Now;
                var x = inputs.WithRange(range.Cutoff(now));
                x.Now = now;
                Findings = FindingRules.Evaluate(x);
            }
            ResultsChanged?.Invoke();
        }

        public void RefreshDrives()
        {
            List<DriveRow> rows = null;
            Background("Reading drives", () => rows = IsItCooked.Drives.List(), ok =>
            {
                if (!ok) return;
                Drives = rows;
                DrivesChanged?.Invoke();
            });
        }

        /// <summary>Runs <paramref name="work"/> on a background thread, then <paramref name="done"/>(succeeded) on the UI thread.</summary>
        public void Background(string what, Action work, Action<bool> done)
        {
            Status = what + "...";
            var t = new Thread(() =>
            {
                string error = null;
                try { work(); }
                catch (Exception ex) { error = ex.Message; }
                Ui(() =>
                {
                    Status = error == null ? "" : what + " failed: " + error;
                    if (done != null) done(error == null);
                });
            });
            t.IsBackground = true;
            t.Name = what;
            t.Start();
        }

        /// <summary>Runs on the UI thread: now if already there, otherwise as soon as it's free.</summary>
        public static void Ui(Action a)
        {
            var app = Application.Current;
            if (app == null) return;
            if (app.Dispatcher.CheckAccess()) a();
            else app.Dispatcher.BeginInvoke(a);
        }

        /// <summary>Stops the tests, the sensor recording and the sensor thread. Called when the window closes.</summary>
        public void Shutdown()
        {
            Tests.StopAll();
            Sensors.Stop();
        }
    }
}
