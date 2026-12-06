// SPDX-License-Identifier: GPL-3.0-or-later
using CommunityToolkit.Mvvm.ComponentModel;

namespace IsItCooked.Pages
{
    /// <summary>A row of a hardware tab's sensor table. Updated in place each second, so selection and scrolling stay put.</summary>
    public sealed class SensorRow : ObservableObject
    {
        public SensorRow(Reading r) { Key = r.Key; Type = r.Type; Name = r.Name; Device = r.Device; }

        public string Key { get; }
        public string Type { get; }
        public string Name { get; }
        public string Device { get; }

        string current = "", min = "", max = "";
        Tone tone = Tone.Normal;
        public string Current { get { return current; } private set { SetProperty(ref current, value); } }
        public string Min { get { return min; } private set { SetProperty(ref min, value); } }
        public string Max { get { return max; } private set { SetProperty(ref max, value); } }
        public Tone CurrentTone { get { return tone; } private set { SetProperty(ref tone, value); } }

        public void Update(Reading r)
        {
            bool info = r.Type == "Info";
            Current = r.Fmt(r.Value);
            Min = info ? "" : r.Fmt(r.Min);
            Max = info ? "" : r.Fmt(r.Max);
            CurrentTone = HardwareSnapshot.ValueTone(r);
        }

        /// <summary>What a screen reader says for the row.</summary>
        public override string ToString() { return Name + (string.IsNullOrEmpty(Device) ? "" : " (" + Device + ")") + ": " + Current; }
    }

    /// <summary>A row of the CPU tab's per-core table.</summary>
    public sealed class CoreRowView : ObservableObject
    {
        string core, load, eff, clock, power, voltage, temp;
        Tone tempTone;
        public string Core { get { return core; } private set { SetProperty(ref core, value); } }
        public string Load { get { return load; } private set { SetProperty(ref load, value); } }
        public string EffectiveClock { get { return eff; } private set { SetProperty(ref eff, value); } }
        public string Clock { get { return clock; } private set { SetProperty(ref clock, value); } }
        public string Power { get { return power; } private set { SetProperty(ref power, value); } }
        public string Voltage { get { return voltage; } private set { SetProperty(ref voltage, value); } }
        public string Temperature { get { return temp; } private set { SetProperty(ref temp, value); } }
        public Tone TemperatureTone { get { return tempTone; } private set { SetProperty(ref tempTone, value); } }

        public void Update(CoreRow r)
        {
            Core = r.Core; Load = r.Load; EffectiveClock = r.EffectiveClock; Clock = r.Clock;
            Power = r.Power; Voltage = r.Voltage; Temperature = r.Temperature; TemperatureTone = r.TemperatureTone;
        }

        public override string ToString()
        {
            return Core + ": load " + Load + ", clock " + Clock + (string.IsNullOrEmpty(Temperature) ? "" : ", " + Temperature);
        }
    }
}
