// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace IsItCooked.Services
{
    /// <summary>
    /// Reads every sensor once a second on its own thread, while a page that shows them is open or the CSV recording is on.
    /// Each reading becomes a <see cref="HardwareSnapshot"/> on that thread; the window gets it through <see cref="Updated"/>.
    /// </summary>
    public sealed class SensorService : ObservableObject
    {
        volatile HwMonitor hw;
        volatile bool stop, wanted;
        volatile SensorCsv csv;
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

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true, Name = "Sensors" };
            t.Start();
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
                if (wanted || w != null)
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

        public void Stop()
        {
            stop = true;
            var w = csv;
            csv = null;
            if (w != null) w.Dispose();
        }
    }
}
