// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using LibreHardwareMonitor.Hardware;

namespace IsItCooked
{
    /// <summary>The only file that touches LibreHardwareMonitorLib types. If the DLL is missing, calls here throw and the caller falls back.</summary>
    static class LhmBridge
    {
        public static object Open()
        {
            var c = new Computer
            {
                IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true, IsMotherboardEnabled = true,
                IsStorageEnabled = true, IsControllerEnabled = true, IsPsuEnabled = true, IsNetworkEnabled = false
            };
            c.Open();
            return c;
        }

        public static void Close(object c) { ((Computer)c).Close(); }

        public static List<Reading> Read(object o)
        {
            var list = new List<Reading>();
            foreach (var h in ((Computer)o).Hardware) Walk(h, null, list);
            return list;
        }

        static void Walk(IHardware h, IHardware parent, List<Reading> list)
        {
            try { h.Update(); } catch { return; }
            var t = parent != null ? parent.HardwareType : h.HardwareType;
            string device = HwMonitor.CleanName(h.Name);
            bool board = t == HardwareType.Motherboard || t == HardwareType.SuperIO || t == HardwareType.EmbeddedController;
            foreach (var s in h.Sensors)
            {
                if (s.Name.StartsWith("D3D") || s.Name.Contains("Fullscreen FPS")) continue;
                var r = new Reading { Device = device, Type = s.SensorType.ToString(), Name = s.Name, Unit = Unit(s.SensorType), Board = board };
                if (s.Value.HasValue) r.Value = s.Value.Value;
                if (s.SensorType == SensorType.Data)
                {
                    if (r.Value.HasValue && r.Value.Value < 1e6) r.Value = r.Value.Value * 1e9;
                    r.Unit = "bytes";
                }
                r.Category = Category(t, s.SensorType, h.Name);
                if (s.SensorType == SensorType.Fan || s.SensorType == SensorType.Control)
                {
                    list.Add(r);
                    if (r.Category != "Fans") list.Add(new Reading { Category = "Fans", Device = device, Type = r.Type, Name = s.Name, Unit = r.Unit, Value = r.Value });
                    continue;
                }
                list.Add(r);
            }
            foreach (var sub in h.SubHardware) Walk(sub, h, list);
        }

        static string Category(HardwareType t, SensorType s, string name)
        {
            switch (t)
            {
                case HardwareType.Cpu: return "CPU";
                case HardwareType.GpuNvidia: case HardwareType.GpuAmd: case HardwareType.GpuIntel: return "GPU";
                case HardwareType.Memory: return "Memory";
                case HardwareType.Storage: return "Storage";
                case HardwareType.Psu: return "Power";
                case HardwareType.Cooler: return "Fans";
            }
            if (s == SensorType.Fan || s == SensorType.Control || s == SensorType.Flow) return "Fans";
            return "Power";   // motherboard / Super I/O voltages, VRM & board temperatures, controllers
        }

        static string Unit(SensorType s)
        {
            switch (s)
            {
                case SensorType.Voltage: return "V";
                case SensorType.Current: return "A";
                case SensorType.Power: return "W";
                case SensorType.Clock: return "MHz";
                case SensorType.Temperature: return "°C";
                case SensorType.Load: case SensorType.Control: case SensorType.Level: return "%";
                case SensorType.Fan: return "RPM";
                case SensorType.Flow: return "L/h";
                case SensorType.Frequency: return "Hz";
                case SensorType.Throughput: return "B/s";
                case SensorType.Energy: return "mWh";
                case SensorType.Noise: return "dBA";
                default: return "";
            }
        }
    }
}
