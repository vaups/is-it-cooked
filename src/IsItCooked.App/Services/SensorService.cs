// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace IsItCooked.Services
{
    /// <summary>
    /// Reads every sensor once a second on its own thread, while a page that shows them is open, the CSV recording is on,
    /// a GPU check records or Power watch is on. Each reading becomes a <see cref="HardwareSnapshot"/> on that thread; the
    /// window gets it through <see cref="Updated"/>.
    /// </summary>
    public sealed class SensorService : ObservableObject
    {
        volatile HwMonitor hw;
        volatile bool stop, wanted;
        volatile SensorCsv csv;
        volatile GpuCheckRecorder check;
        volatile PowerWatchLog watch;
        bool checkStarting;
        readonly object checkGate = new object();
        readonly List<int[]> cores = Native.PhysicalCores();

        /// <summary>Set while the Overview, the Hardware or the Games page is showing.</summary>
        public bool Wanted { get { return wanted; } set { wanted = value; } }

        public HardwareSnapshot Latest { get; private set; }
        public SensorHistory History { get; } = new SensorHistory(120);
        /// <summary>The hottest CPU and GPU while Counter-Strike 2 ran, this session (Games > Checklist). Memory only.</summary>
        public GameTemps GameTemps { get; } = new GameTemps(Games.Cs2.IsRunning);
        public IList<int[]> PhysicalCores { get { return cores; } }

        /// <summary>A new snapshot, on the UI thread.</summary>
        public event Action<HardwareSnapshot> Updated;

        /// <summary>False until the sensor driver (or HWiNFO) gives CPU temperature, power and voltages.</summary>
        public bool CpuSensorsOk { get { var h = hw; return h != null && h.CpuSensorsOk; } }
        /// <summary>What's missing and why, in plain words.</summary>
        public string Missing { get { var h = hw; return h == null ? "" : h.Missing ?? ""; } }
        public bool Ready { get { return hw != null; } }

        bool recording;
        public bool Recording { get { return recording; } private set { SetProperty(ref recording, value); } }

        bool watching;
        /// <summary>Power watch is on (Hardware > Power): a few readings go to disk each second (see <see cref="PowerWatch"/>).</summary>
        public bool Watching { get { return watching; } private set { SetProperty(ref watching, value); } }

        public void Start()
        {
            // Files left from earlier are watches that were cut off: they stay, the oldest go.
            PowerWatchStore.Tidy();
            if (AppSettings.PowerWatch) SetPowerWatch(true);
            var t = new Thread(Loop) { IsBackground = true, Name = "Sensors" };
            t.Start();
        }

        /// <summary>Turns Power watch on or off and remembers it for the next start. Returns the line for the status bar, or "".</summary>
        public string SetPowerWatch(bool on)
        {
            AppSettings.PowerWatch = on;
            var p = watch;
            if (!on)
            {
                watch = null;
                if (p != null) p.Dispose();
                Watching = false;
                return "";
            }
            if (p != null) return "";
            try { watch = new PowerWatchLog(PowerWatchStore.NewPath(DateTime.Now)); }
            catch (Exception ex) { Watching = false; return "Power watch couldn't start: " + ex.Message; }
            Watching = true;
            return "";
        }

        void Loop()
        {
            HwMonitor monitor;
            try { monitor = new HwMonitor(); }
            catch (Exception ex) { AppState.Ui(() => AppState.Current.Status = "Sensors unavailable: " + ex.Message); return; }
            hw = monitor;
            while (!stop)
            {
                var w = csv;
                var c = check;
                var p = watch;
                if (wanted || w != null || c != null || p != null)
                {
                    List<Reading> list;
                    try { list = monitor.Update(); }
                    catch (Exception ex)
                    {
                        AppState.Ui(() => AppState.Current.Status = "Sensor read error: " + ex.Message);
                        Thread.Sleep(2000);
                        continue;
                    }
                    var snap = HardwareSnapshot.From(list, cores);
                    History.Add(list);
                    if (w != null) w.Write(list, DateTime.Now);
                    if (p != null) p.Write(PowerSample.From(snap, DateTime.Now));
                    if (c != null) Record(c, list, snap);
                    Latest = snap;
                    GameTemps.Add(snap, DateTime.Now);
                    AppState.Ui(() => { var h = Updated; if (h != null) h(snap); });
                }
                Thread.Sleep(1000);
            }
            try { monitor.Dispose(); } catch { }
        }

        public void ResetMinMax() { var h = hw; if (h != null) h.ResetMinMax(); }

        /// <summary>Starts or stops "Record to CSV". Returns the line for the status bar.</summary>
        public string ToggleRecording()
        {
            var w = csv;
            if (w != null)
            {
                csv = null;
                w.Dispose();
                Recording = false;
                return "Recording stopped";
            }
            string path = SensorCsv.DefaultPath(DateTime.Now);
            try { csv = new SensorCsv(path); }
            catch (Exception ex) { return "Couldn't start recording: " + ex.Message; }
            Recording = true;
            return "Recording to " + path;
        }

        // ---- GPU check ----

        /// <summary>The GPU check that's recording, or null.</summary>
        public GpuCheckRecorder CurrentGpuCheck { get { return check; } }

        /// <summary>Each second while a GPU check records, on the UI thread.</summary>
        public event Action<GpuCheckRecorder> GpuCheckUpdated;

        /// <summary>
        /// A GPU check stopped (Stop, or by itself after an hour), on the UI thread, with the saved file's path. The path is
        /// null when the check was too short or couldn't be saved.
        /// </summary>
        public event Action<GpuCheckRecorder, string> GpuCheckFinished;

        /// <summary>
        /// Starts a GPU check, unless one is running or starting. Its setup reads the PC for a few seconds, so that happens
        /// on a background thread; <see cref="GpuCheckUpdated"/> fires once it runs.
        /// </summary>
        public bool StartGpuCheck(string note)
        {
            lock (checkGate)
            {
                if (check != null || checkStarting) return false;
                checkStarting = true;
            }
            var t = new Thread(() =>
            {
                GpuCheckRecorder r = null;
                try { r = GpuCheckRecorder.Start(note, DateTime.Now); } catch { }
                lock (checkGate) { check = r; checkStarting = false; }
                AppState.Ui(() =>
                {
                    if (r == null) { AppState.Current.Status = "GPU check couldn't start"; return; }
                    var h = GpuCheckUpdated; if (h != null) h(r);
                });
            }) { IsBackground = true, Name = "GPU check start" };
            t.Start();
            return true;
        }

        /// <summary>Stops the GPU check. It's saved with the next sensor update.</summary>
        public void StopGpuCheck()
        {
            var c = check;
            if (c != null) c.Stop(DateTime.Now);
        }

        void Record(GpuCheckRecorder c, List<Reading> list, HardwareSnapshot snap)
        {
            try { c.Add(list, snap.MainGpu, DateTime.Now); } catch { }   // a bad second must not stop the sensors
            if (c.Done) Finish(c);
            else AppState.Ui(() => { var h = GpuCheckUpdated; if (h != null) h(c); });
        }

        /// <summary>Saves a stopped check (unless it's too short) and tells the window.</summary>
        void Finish(GpuCheckRecorder c)
        {
            lock (checkGate)
            {
                if (check != c) return;
                check = null;
            }
            string path = null;
            if (!c.TooShort)
                try { path = GpuCheckStore.Save(c.ToFile()); } catch { }
            AppState.Ui(() => { var h = GpuCheckFinished; if (h != null) h(c, path); });
        }

        public void Stop()
        {
            stop = true;
            var w = csv;
            csv = null;
            if (w != null) w.Dispose();
            // The app closing is no power cut: the watch's file goes. The setting stays, so it starts again next time.
            var p = watch;
            watch = null;
            if (p != null) p.Dispose();
            // A check still recording when the window closes is kept, if it's long enough.
            var c = check;
            if (c != null) { c.Stop(DateTime.Now); Finish(c); }
        }
    }
}
