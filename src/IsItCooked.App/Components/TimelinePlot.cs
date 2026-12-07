// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace IsItCooked.Components
{
    /// <summary>
    /// The crash timeline's bars: one column per hour, day, week or month, stacked serious (red) / warnings (amber) / other
    /// (grey), with a thin blue line where a GPU driver, BIOS or Windows update happened, and a diamond above the bars for
    /// each GPU check. Drawn directly (no chart library). Hover or the arrow keys pick a column (<see cref="CurrentChanged"/>);
    /// a click, Enter or Space opens it (<see cref="Activated"/>). A click on a diamond, or G, opens the check (<see cref="CheckActivated"/>).
    /// </summary>
    public sealed class TimelinePlot : FrameworkElement
    {
        Timeline data;
        DateTime now = DateTime.Now;
        int hovered = -1, selected = -1;
        Typeface typeface;

        const double MarkerBand = 18, AxisBand = 20, AxisLeft = 30, Gap = 2, MaxBar = 24, Radius = 4;

        public TimelinePlot()
        {
            MinHeight = 90;
            Focusable = true;
            FocusVisualStyle = null;   // the focused column gets its own outline
            SnapsToDevicePixels = true;
            AutomationProperties.SetName(this, "Crash timeline");
        }

        /// <summary>The column under the mouse, or the one picked with the keyboard: -1 when none.</summary>
        public event Action<TimelineBucket> CurrentChanged;
        /// <summary>A column was clicked, or Enter or Space pressed on it.</summary>
        public event Action<TimelineBucket> Activated;
        /// <summary>A GPU check's diamond was clicked, or G pressed on its column (or Enter on a column with only a check).</summary>
        public event Action<GpuCheckMarker> CheckActivated;

        const double DiamondRadius = 5, DiamondHit = 8;

        /// <summary>Where a time falls across the plot, inside its column.</summary>
        double XOf(TimelineBucket b, DateTime t)
        {
            var plot = Plot;
            int i = data.Buckets.IndexOf(b);
            double frac = (t - b.Start).TotalSeconds / Math.Max(1, (b.End - b.Start).TotalSeconds);
            return Math.Round(plot.Left + Slot * (i + Math.Max(0, Math.Min(1, frac)))) + 0.5;
        }

        /// <summary>The GPU checks with their x, oldest first.</summary>
        System.Collections.Generic.List<Tuple<GpuCheckMarker, double>> CheckSpots()
        {
            var spots = new System.Collections.Generic.List<Tuple<GpuCheckMarker, double>>();
            if (data == null || data.Checks == null) return spots;
            foreach (var b in data.Buckets)
                foreach (var c in b.Checks) spots.Add(Tuple.Create(c, XOf(b, c.Time)));
            return spots;
        }

        /// <summary>The check whose diamond is at this point, or null.</summary>
        GpuCheckMarker CheckAt(Point p)
        {
            if (p.Y > MarkerBand + 2) return null;
            return CheckSpots().Where(s => Math.Abs(s.Item2 - p.X) <= DiamondHit).OrderBy(s => Math.Abs(s.Item2 - p.X)).Select(s => s.Item1).FirstOrDefault();
        }

        /// <summary>The newest check in a column, or null.</summary>
        static GpuCheckMarker LastCheck(TimelineBucket b) { return b == null || b.Checks == null ? null : b.Checks.LastOrDefault(); }

        public Timeline Data { get { return data; } }

        public void Show(Timeline timeline, DateTime at)
        {
            data = timeline; now = at;
            hovered = -1;
            if (data == null || selected >= data.Buckets.Count) selected = -1;
            InvalidateVisual();
            CurrentChanged?.Invoke(Current);
        }

        /// <summary>The hovered column, else the keyboard's one while focused, else null.</summary>
        public TimelineBucket Current
        {
            get
            {
                if (data == null) return null;
                int i = hovered >= 0 ? hovered : IsKeyboardFocused ? selected : -1;
                return i >= 0 && i < data.Buckets.Count ? data.Buckets[i] : null;
            }
        }

        /// <summary>The keyboard's column (kept when the focus leaves), for Invoke through UI Automation.</summary>
        public TimelineBucket Selected { get { return data != null && selected >= 0 && selected < data.Buckets.Count ? data.Buckets[selected] : null; } }

        Rect Plot { get { return new Rect(AxisLeft, MarkerBand, Math.Max(0, ActualWidth - AxisLeft), Math.Max(0, ActualHeight - MarkerBand - AxisBand)); } }

        double Slot { get { return data == null || data.Buckets.Count == 0 ? 0 : Plot.Width / data.Buckets.Count; } }

        int IndexAt(Point p)
        {
            var plot = Plot;
            if (data == null || data.Buckets.Count == 0 || p.X < plot.Left || p.X > plot.Right) return -1;
            return Math.Max(0, Math.Min(data.Buckets.Count - 1, (int)((p.X - plot.Left) / Slot)));
        }

        /// <summary>A clean top for the scale: 1, 2, 3, 4, 5, 10, 15, 20, 25, 50...</summary>
        static int NiceMax(int max)
        {
            if (max <= 5) return Math.Max(1, max);
            foreach (int step in new[] { 5, 10, 25, 50, 100, 250, 500, 1000 })
                if (max <= step * 4) return (int)Math.Ceiling(max / (double)step) * step;
            return max;
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 80 || h < 60) return;
            if (typeface == null) typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // the whole area takes the mouse
            var plot = Plot;
            // Pens are not frozen: freezing would freeze the shared brand brushes, which change colour with the theme.
            var hair = new Pen(Brand.Muted, 1);

            if (data == null)
            {
                Text(dc, "Scanning...", Brand.Muted, 13, new Point(w / 2, h / 2), dip, 0.5);
                return;
            }
            int n = data.Buckets.Count, top = NiceMax(data.Max);
            double slot = Slot, bar = Math.Max(1, Math.Min(MaxBar, slot - Gap)), baseY = Math.Round(plot.Bottom) + 0.5;

            // Recessive scale: the baseline, a line at the top value and its number.
            dc.PushOpacity(0.5); dc.DrawLine(hair, new Point(plot.Left, baseY), new Point(plot.Right, baseY)); dc.Pop();
            double topY = Math.Round(plot.Top) + 0.5;
            dc.PushOpacity(0.2); dc.DrawLine(hair, new Point(plot.Left, topY), new Point(plot.Right, topY)); dc.Pop();
            Text(dc, top.ToString(CultureInfo.CurrentCulture), Brand.Muted, 11, new Point(AxisLeft - 6, topY), dip, 1, middle: true);
            Text(dc, "0", Brand.Muted, 11, new Point(AxisLeft - 6, baseY), dip, 1, middle: true);

            // The column under the mouse or the keyboard's column: a faint wash behind it.
            var cur = Current;
            if (cur != null)
            {
                int i = data.Buckets.IndexOf(cur);
                dc.PushOpacity(0.14);
                dc.DrawRectangle(Brand.Muted, null, new Rect(plot.Left + i * slot, plot.Top, Math.Max(1, slot), plot.Height));
                dc.Pop();
            }

            // Changes: thin lines behind the bars; a word on top when there is room. Monthly Windows updates stay faint and unlabelled.
            var checks = CheckSpots();
            double lastLabelRight = double.MinValue;
            foreach (var c in data.Changes)
            {
                var b = data.Buckets.FirstOrDefault(x => x.Changes.Contains(c));
                if (b == null) continue;
                double x = XOf(b, c.Time);
                bool minor = c.Kind == ChangeKind.WindowsUpdate;
                dc.PushOpacity(minor ? 0.35 : 0.9);
                dc.DrawLine(new Pen(Brand.Info, 1), new Point(x, plot.Top - 4), new Point(x, baseY));
                dc.Pop();
                if (minor) continue;
                var ft = Format(c.Marker, Brand.Muted, 11, dip);
                double left = Math.Max(0, Math.Min(w - ft.Width, x - ft.Width / 2));
                if (left < lastLabelRight + 4) continue;
                if (checks.Any(s => s.Item2 > left - DiamondHit && s.Item2 < left + ft.Width + DiamondHit)) continue;   // the check's diamond wins
                dc.DrawText(ft, new Point(left, 0));
                lastLabelRight = left + ft.Width;
            }

            // GPU checks: a diamond in the band above the bars, in the colour of its verdict (the readout says it in words).
            foreach (var s in checks)
            {
                double cy = MarkerBand / 2;
                var brush = Brand.For(Levels.ToTone(s.Item1.Level));
                var g = new StreamGeometry();
                using (var c = g.Open())
                {
                    c.BeginFigure(new Point(s.Item2, cy - DiamondRadius), true, true);
                    c.LineTo(new Point(s.Item2 + DiamondRadius, cy), true, false);
                    c.LineTo(new Point(s.Item2, cy + DiamondRadius), true, false);
                    c.LineTo(new Point(s.Item2 - DiamondRadius, cy), true, false);
                }
                g.Freeze();
                dc.DrawGeometry(brush, new Pen(Brand.Text, 0.75), g);
            }

            // Bars, from the baseline up: serious, warnings, other. A 2px gap between parts; the top end is rounded.
            double scale = plot.Height / top;
            for (int i = 0; i < n; i++)
            {
                var b = data.Buckets[i];
                if (b.Total == 0) continue;
                double x = plot.Left + i * slot + (slot - bar) / 2, y = plot.Bottom;
                var parts = new[] { Tuple.Create(b.Serious, (Brush)Brand.Bad), Tuple.Create(b.Warnings, (Brush)Brand.Warn), Tuple.Create(b.Other, (Brush)Brand.Muted) }
                    .Where(p => p.Item1 > 0).ToList();
                for (int k = 0; k < parts.Count; k++)
                {
                    double ph = Math.Max(2, parts[k].Item1 * scale - (k > 0 ? Gap : 0));
                    if (k > 0) y -= Gap;
                    bool last = k == parts.Count - 1;
                    dc.DrawGeometry(parts[k].Item2, null, Column(new Rect(x, y - ph, bar, ph), last ? Math.Min(Radius, Math.Min(bar / 2, ph)) : 0));
                    y -= ph;
                }
            }

            // Dates along the bottom, newest on the right, spaced so they never touch.
            int maxTicks = Math.Max(2, (int)(plot.Width / 96));
            int step = Math.Max(1, (int)Math.Ceiling(n / (double)maxTicks));
            double lastLeft = double.MaxValue;
            for (int i = n - 1; i >= 0; i -= step)
            {
                var ft = Format(Tick(data.Buckets[i].Start), Brand.Muted, 11, dip);
                double cx = plot.Left + (i + 0.5) * slot;
                double left = Math.Max(plot.Left, Math.Min(w - ft.Width, cx - ft.Width / 2));
                if (left + ft.Width + 8 > lastLeft) continue;
                dc.DrawText(ft, new Point(left, baseY + 4));
                lastLeft = left;
            }

            if (data.Total == 0)
                Text(dc, "No crashes", Brand.Muted, 13, new Point(plot.Left + plot.Width / 2, plot.Top + plot.Height / 2), dip, 0.5, middle: true);

            // Keyboard focus: an outline around the picked column.
            if (IsKeyboardFocused && selected >= 0 && selected < n)
                dc.DrawRectangle(null, new Pen(Brand.Text, 1), new Rect(Math.Round(plot.Left + selected * slot) + 0.5, plot.Top - 2.5, Math.Max(3, Math.Round(slot) - 1), plot.Height + 3));
        }

        string Tick(DateTime t)
        {
            var en = CultureInfo.InvariantCulture;
            switch (data.Unit)
            {
                case TimelineUnit.Hour: return t.ToString("HH:mm", en);
                case TimelineUnit.Month: return t.ToString(t.Month == 1 ? "MMM yyyy" : "MMM", en);
                default: return t.ToString(t.Year == now.Year ? "MMM d" : "MMM d, yyyy", en);
            }
        }

        /// <summary>A bar part: square at the bottom, rounded corners at the top when <paramref name="r"/> &gt; 0.</summary>
        static Geometry Column(Rect r, double radius)
        {
            if (radius <= 0.5) return new RectangleGeometry(r);
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(new Point(r.Left, r.Bottom), true, true);
                c.LineTo(new Point(r.Left, r.Top + radius), false, false);
                c.ArcTo(new Point(r.Left + radius, r.Top), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
                c.LineTo(new Point(r.Right - radius, r.Top), false, false);
                c.ArcTo(new Point(r.Right, r.Top + radius), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
                c.LineTo(new Point(r.Right, r.Bottom), false, false);
            }
            g.Freeze();
            return g;
        }

        FormattedText Format(string text, Brush brush, double size, double dip)
        {
            return new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush, dip);
        }

        /// <summary>Draws text; <paramref name="anchor"/> 0 = left edge at the point, 0.5 = centred, 1 = right edge.</summary>
        void Text(DrawingContext dc, string text, Brush brush, double size, Point at, double dip, double anchor, bool middle = false)
        {
            var ft = Format(text, brush, size, dip);
            dc.DrawText(ft, new Point(at.X - ft.Width * anchor, middle ? at.Y - ft.Height / 2 : at.Y));
        }

        // ---- mouse ----

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var p = e.GetPosition(this);
            int i = IndexAt(p);
            Cursor = (i >= 0 && data.Buckets[i].Total > 0) || CheckAt(p) != null ? Cursors.Hand : null;
            if (i == hovered) return;
            hovered = i;
            InvalidateVisual();
            CurrentChanged?.Invoke(Current);
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            if (hovered < 0) return;
            hovered = -1;
            InvalidateVisual();
            CurrentChanged?.Invoke(Current);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            var p = e.GetPosition(this);
            int i = IndexAt(p);
            var check = CheckAt(p);
            if (check != null)
            {
                if (i >= 0) selected = i;
                CheckActivated?.Invoke(check);
                return;
            }
            if (i < 0) return;
            selected = i;
            Activated?.Invoke(data.Buckets[i]);
        }

        // ---- keyboard: Left/Right move a column, Ctrl jumps to the next column with events, Home/End, Enter/Space open it ----

        protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            if (data != null && data.Buckets.Count > 0 && selected < 0)
            {
                int last = data.Buckets.FindLastIndex(b => b.Total > 0);
                selected = last >= 0 ? last : data.Buckets.Count - 1;
            }
            InvalidateVisual();
            CurrentChanged?.Invoke(Current);
        }

        protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
        {
            base.OnLostKeyboardFocus(e);
            InvalidateVisual();
            CurrentChanged?.Invoke(Current);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (data == null || data.Buckets.Count == 0) return;
            int n = data.Buckets.Count, i = selected < 0 ? n - 1 : selected;
            bool jump = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            switch (e.Key)
            {
                case Key.Left: i = jump ? Find(i, -1) : i - 1; break;
                case Key.Right: i = jump ? Find(i, +1) : i + 1; break;
                case Key.Home: i = 0; break;
                case Key.End: i = n - 1; break;
                case Key.PageUp: i -= 7; break;
                case Key.PageDown: i += 7; break;
                case Key.Enter:
                case Key.Space:
                    if (selected >= 0)
                    {
                        var b = data.Buckets[selected];
                        // A column with a GPU check and no crashes: the check is what there is to open.
                        if (b.Total == 0 && LastCheck(b) != null) CheckActivated?.Invoke(LastCheck(b));
                        else Activated?.Invoke(b);
                    }
                    e.Handled = true;
                    return;
                case Key.G:
                    if (selected >= 0 && LastCheck(data.Buckets[selected]) != null) CheckActivated?.Invoke(LastCheck(data.Buckets[selected]));
                    e.Handled = true;
                    return;
                default: return;
            }
            e.Handled = true;
            selected = Math.Max(0, Math.Min(n - 1, i));
            InvalidateVisual();
            CurrentChanged?.Invoke(Current);
        }

        /// <summary>The next column with events in that direction, or where we are when there is none.</summary>
        int Find(int from, int dir)
        {
            for (int i = from + dir; i >= 0 && i < data.Buckets.Count; i += dir)
                if (data.Buckets[i].Total > 0 || data.Buckets[i].Checks.Count > 0) return i;
            return from;
        }

        protected override AutomationPeer OnCreateAutomationPeer() { return new PlotPeer(this); }

        /// <summary>For screen readers and UI Automation: a "chart" that can be invoked (opens the picked column).</summary>
        sealed class PlotPeer : FrameworkElementAutomationPeer, IInvokeProvider
        {
            public PlotPeer(TimelinePlot owner) : base(owner) { }
            TimelinePlot Plot { get { return (TimelinePlot)Owner; } }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Custom; }
            protected override string GetLocalizedControlTypeCore() { return "chart"; }
            protected override string GetClassNameCore() { return "TimelinePlot"; }
            protected override bool IsKeyboardFocusableCore() { return true; }
            public override object GetPattern(PatternInterface p) { return p == PatternInterface.Invoke ? this : base.GetPattern(p); }

            public void Invoke()
            {
                var p = Plot;
                var b = p.Selected ?? (p.data == null ? null : p.data.Buckets.LastOrDefault(x => x.Total > 0));
                if (b != null) p.Activated?.Invoke(b);
            }
        }
    }
}
