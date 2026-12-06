// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Principal;
using System.Threading;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace IsItCooked.Services
{
    /// <summary>
    /// What all the pages share: the last scan, the status line, and the sensor, update and stability-test services.
    /// Slow work runs on background threads; results are swapped in on the UI thread and announced with events.
    /// </summary>
    public sealed class AppState : ObservableObject
    {
        public static AppState Current { get; } = new AppState();

        AppState()
        {
            try { IsAdmin = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); } catch { }
        }

        public bool IsAdmin { get; }

        string status = "Ready";
        /// <summary>The line at the bottom of the sidebar.</summary>
        public string Status { get { return status; } set { SetProperty(ref status, value); } }

        // ---- the last scan: each list is replaced as a whole, on the UI thread ----
        public string Inventory { get; private set; } = "";
        public List<Finding> Findings { get; private set; } = new List<Finding>();
        public List<CrashEvent> Events { get; private set; } = new List<CrashEvent>();
        public List<DumpInfo> Dumps { get; private set; } = new List<DumpInfo>();
        public List<DriveRow> Drives { get; private set; } = new List<DriveRow>();
        public bool HasScanned { get; private set; }
        /// <summary>How many days of event logs the last scan read.</summary>
        public int ScannedDays { get; private set; }

        bool scanning;
        public bool Scanning { get { return scanning; } private set { SetProperty(ref scanning, value); } }

        /// <summary>After each scan, on the UI thread.</summary>
        public event Action ScanFinished;
        /// <summary>When the drive list changes (scan or the Drive test's Refresh), on the UI thread.</summary>
        public event Action DrivesChanged;

        /// <summary>The range Crashes &amp; errors shows. A scan always reads at least a year, so the Overview doesn't depend on it.</summary>
        public TimeRange CrashRange { get; set; } = AppSettings.DefaultRange;

        public SensorService Sensors { get; } = new SensorService();
        public UpdateService Updates { get; } = new UpdateService();
        public TestRunner Tests { get; } = new TestRunner();

        public void Rescan()
        {
            if (Scanning) return;
            Scanning = true;
            int days = Math.Max(CrashRange.Days, 365);
            string inventory = null;
            List<CrashEvent> events = null; List<DriveRow> drives = null; List<Finding> findings = null;
            var dumps = new List<DumpInfo>();
            Background("Scanning logs, crash dumps and drives", () =>
            {
                inventory = SystemInfo.Inventory();
                events = EventScanner.Scan(days);
                try { foreach (var f in Directory.GetFiles(@"C:\Windows\Minidump", "*.dmp")) dumps.Add(DumpAnalyzer.Analyze(f)); }
                catch { if (!IsAdmin) inventory += "Crash dumps: need administrator mode to read." + Environment.NewLine; }
                drives = IsItCooked.Drives.List();
                findings = SystemInfo.Findings(events, drives, dumps);
            }, ok =>
            {
                Scanning = false;
                if (!ok) return;
                Inventory = inventory; Events = events; Dumps = dumps; Drives = drives; Findings = findings; HasScanned = true; ScannedDays = days;
                DrivesChanged?.Invoke();
                ScanFinished?.Invoke();
                Status = HealthSummary.StatusLine(findings, DateTime.Now);
            });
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
                    Status = error == null ? "Ready" : what + " failed: " + error;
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
