// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace IsItCooked.Components
{
    /// <summary>
    /// A GPU check's three small charts on one time axis: clock, temperature (core and hot spot) and GPU load, each with its
    /// own scale. One check: the whole recording, with the seconds that weren't game time greyed. Two checks (compare): both
    /// on the minutes of game time, the newer in blue and the older in dashed orange (a pair colour-blind people tell apart
    /// too), with a legend and labels on the lines. Hover or the arrow keys read out the values at that moment.
    /// Drawn directly (no chart library); the colours follow the theme.
    /// </summary>
    public sealed class GpuCheckCharts : UserControl
    {
        /// <summary>
        /// The second colour (hot spot, the older check): orange, which stays apart from the brand blue for colour-blind
        /// people. Never frozen: it follows the theme like the brand brushes.
        /// </summary>
        public static readonly SolidColorBrush Second = new SolidColorBrush(Color.FromRgb(240, 150, 40));

        static GpuCheckCharts()
        {
            // Brand.Text changes colour with the theme: retint the orange to match (lighter on dark, darker on light).
            Brand.Text.Changed += (s, e) => Retint();
            Retint();
        }

        static void Retint()
        {
            var t = Brand.Text.Color;
            bool dark = (0.2126 * t.R + 0.7152 * t.G + 0.0722 * t.B) / 255 > 0.5;
            if (!Second.IsFrozen) Second.Color = dark ? Color.FromRgb(240, 150, 40) : Color.FromRgb(196, 90, 0);
        }

        readonly WrapPanel legend = new WrapPanel { Margin = new Thickness(0, 0, 0, 4) };
        readonly Plot plot;
        readonly TextBlock readout = new TextBlock { FontSize = 13, MinHeight = 18, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };

        public GpuCheckCharts()
        {
            Focusable = false;
            plot = new Plot { Height = 318 };
            plot.CursorChanged += ShowReadout;
            readout.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            AutomationProperties.SetLiveSetting(readout, AutomationLiveSetting.Polite);
            var stack = new StackPanel();
            stack.Children.Add(legend);
            stack.Children.Add(plot);
            stack.Children.Add(readout);
            Content = stack;
        }

        /// <summary>One check: the whole recording, the seconds that weren't game time greyed.</summary>
        public void Show(GpuCheckResult check)
        {
            var tracks = new List<Track>();
            if (check != null) tracks.Add(Track.From(check, false, "", Brand.Accent, false));
            plot.Show(tracks, false);
            legend.Children.Clear();
            if (tracks.Count > 0 && tracks[0].Counted.Any(c => !c)) AddSwatch(Brand.Muted, "Not counted", band: true);
            legend.Visibility = legend.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ShowReadout();
        }

        /// <summary>Two checks on the minutes of game time: <paramref name="older"/> dashed orange, <paramref name="newer"/> blue.</summary>
        public void Show(GpuCheckResult older, GpuCheckResult newer)
        {
            if (older == null || newer == null) { Show(older ?? newer); return; }
            string a = CheckName(older.Info, newer.Info), b = CheckName(newer.Info, older.Info);
            var tracks = new List<Track>
            {
                Track.From(older, true, a, Second, true),
                Track.From(newer, true, b, Brand.Accent, false),
            };
            plot.Show(tracks, true);
            legend.Children.Clear();
            AddSwatch(Second, a, dashed: true);
            AddSwatch(Brand.Accent, b, dashed: false);
            legend.Visibility = Visibility.Visible;
            ShowReadout();
        }

        /// <summary>"Dec 6", or "Dec 6 19:02" when the other check is from the same day.</summary>
        static string CheckName(GpuCheckInfo info, GpuCheckInfo other)
        {
            var now = DateTime.Now;
            string day = Dates.Short(info.Start, now);
            return other != null && other.Start.Date == info.Start.Date ? day + " " + info.Start.ToString("HH:mm", CultureInfo.InvariantCulture) : day;
        }

        void AddSwatch(Brush brush, string text, bool dashed = false, bool band = false)
        {
            FrameworkElement mark;
            if (band) mark = new Rectangle { Width = 14, Height = 10, Fill = brush, Opacity = 0.35, RadiusX = 2, RadiusY = 2 };
            else
            {
                var line = new Line { X1 = 0, Y1 = 5, X2 = 18, Y2 = 5, Stroke = brush, StrokeThickness = 2.5, Width = 18, Height = 10 };
                if (dashed) line.StrokeDashArray = new DoubleCollection { 2, 1.5 };
                mark = line;
            }
            mark.Margin = new Thickness(0, 0, 6, 0);
            mark.VerticalAlignment = VerticalAlignment.Center;
            var label = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
            label.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            item.Children.Add(mark);
            item.Children.Add(label);
            legend.Children.Add(item);
        }

        void ShowReadout()
        {
            string text = plot.Readout();
            if (readout.Text == text) return;
            readout.Text = text;
            // Screen readers hear the values as the arrow keys move through the check.
            if (plot.IsKeyboardFocused && text.Length > 0)
                (UIElementAutomationPeer.FromElement(readout) ?? UIElementAutomationPeer.CreatePeerForElement(readout))
                    ?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        // ---- the data ----

        /// <summary>One check's points: x in seconds on the axis (since the start, or of game time when comparing).</summary>
        sealed class Track
        {
            public string Name = "";
            public Brush Brush;
            public bool Dashed;
            public double[] X = new double[0];
            public GpuSample[] S = new GpuSample[0];
            public bool[] Counted = new bool[0];
            public double MaxX { get { return X.Length == 0 ? 0 : X[X.Length - 1]; } }

            public static Track From(GpuCheckResult r, bool countedOnly, string name, Brush brush, bool dashed)
            {
                var all = (r.Samples ?? new List<GpuSample>()).ToList();
                var counted = new bool[all.Count];
                for (int i = 0; i < all.Count; i++)
                    counted[i] = r.Counted != null && i < r.Counted.Length ? r.Counted[i] : GpuCheck.IsCounted(all[i]);
                var t = new Track { Name = name, Brush = brush, Dashed = dashed };
                var x = new List<double>(); var s = new List<GpuSample>(); var c = new List<bool>();
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] == null || (countedOnly && !counted[i])) continue;
                    x.Add(countedOnly ? x.Count : all[i].Time);
                    s.Add(all[i]);
                    c.Add(counted[i]);
                }
                t.X = x.ToArray(); t.S = s.ToArray(); t.Counted = c.ToArray();
                return t;
            }

            /// <summary>The point nearest to <paramref name="x"/>, or -1 when none is within <paramref name="within"/> seconds.</summary>
            public int Nearest(double x, double within)
            {
                if (X.Length == 0) return -1;
                int i = Array.BinarySearch(X, x);
                if (i < 0)
                {
                    i = ~i;
                    if (i >= X.Length) i = X.Length - 1;
                    else if (i > 0 && x - X[i - 1] < X[i] - x) i--;
                }
                return Math.Abs(X[i] - x) <= within ? i : -1;
            }
        }

        /// <summary>One line on a chart.</summary>
        sealed class Series
        {
            public Track T;
            public Func<GpuSample, double?> Get;
            public Brush Brush;
            public bool Dashed;
            public string Label;
        }

        /// <summary>One of the three charts.</summary>
        sealed class Chart
        {
            /// <summary>"Clock"; <see cref="Unit"/> follows a value ("2,610 MHz"), <see cref="AxisUnit"/> the title ("Clock · MHz").</summary>
            public string Title = "", Unit = "", AxisUnit = "";
            public List<Series> Lines = new List<Series>();
            public double Lo, Hi;
            public Rect Area;
            public string Format(double v) { return v.ToString("N0", CultureInfo.InvariantCulture) + Unit; }
        }

        // ---- the drawing ----

        sealed class Plot : FrameworkElement
        {
            List<Track> tracks = new List<Track>();
            List<Chart> charts = new List<Chart>();
            bool compare;
            double maxX = 1;
            double? cursor;   // seconds on the axis, while hovered or picked with the keyboard
            bool hovering;
            Typeface typeface;
            // Built once per size: the lines and grey bands are frozen geometry, so hover only redraws the cursor.
            Size built;
            readonly List<Tuple<Geometry, Pen>> strokes = new List<Tuple<Geometry, Pen>>();
            Geometry bands;
            double gutterLeft = 44, gutterRight;

            const double TitleBand = 18, ChartGap = 10, AxisBand = 18;

            public Plot()
            {
                Focusable = true;
                FocusVisualStyle = null;   // the cursor line shows where the keyboard is
                SnapsToDevicePixels = true;
                AutomationProperties.SetName(this, "GPU check charts");
            }

            public event Action CursorChanged;

            public void Show(List<Track> list, bool twoChecks)
            {
                tracks = list ?? new List<Track>();
                compare = twoChecks;
                maxX = Math.Max(1, tracks.Select(t => t.MaxX).DefaultIfEmpty(0).Max());
                charts = Build();
                cursor = null; hovering = false;
                built = Size.Empty;
                AutomationProperties.SetHelpText(this, Summary());
                InvalidateVisual();
                CursorChanged?.Invoke();
            }

            List<Chart> Build()
            {
                var clock = new Chart { Title = "Clock", Unit = " MHz", AxisUnit = "MHz" };
                var temp = new Chart { Title = "Temperature", Unit = " °C", AxisUnit = "°C" };
                var load = new Chart { Title = "GPU load", Unit = "%", AxisUnit = "%" };
                foreach (var t in tracks)
                {
                    // One check: core blue, hot spot orange. Two: each check its own colour, both its lines, the older dashed.
                    var hot = compare ? t.Brush : Second;
                    clock.Lines.Add(new Series { T = t, Get = s => s.ClockMhz, Brush = t.Brush, Dashed = t.Dashed, Label = compare ? t.Name : null });
                    temp.Lines.Add(new Series { T = t, Get = s => s.TempC, Brush = t.Brush, Dashed = t.Dashed, Label = "Core" });
                    if (t.S.Any(s => s.HotSpotC.HasValue))
                        temp.Lines.Add(new Series { T = t, Get = s => s.HotSpotC, Brush = hot, Dashed = t.Dashed, Label = "Hot spot" });
                    load.Lines.Add(new Series { T = t, Get = s => s.Load, Brush = t.Brush, Dashed = t.Dashed, Label = compare ? t.Name : null });
                }
                Scale(clock, 100, 200);
                Scale(temp, 5, 10);
                load.Lo = 0; load.Hi = 100;
                return new List<Chart> { clock, temp, load };
            }

            /// <summary>
            /// A clean range around the game-time values (idle seconds would squash the scale; they're drawn at the edge,
            /// greyed). All values when no second counted.
            /// </summary>
            static void Scale(Chart c, double unit, double minSpan)
            {
                var vals = new List<double>();
                foreach (var l in c.Lines)
                    for (int i = 0; i < l.T.S.Length; i++)
                    {
                        var v = l.Get(l.T.S[i]);
                        if (v.HasValue && l.T.Counted[i]) vals.Add(v.Value);
                    }
                if (vals.Count == 0)
                    foreach (var l in c.Lines) foreach (var s in l.T.S) { var v = l.Get(s); if (v.HasValue) vals.Add(v.Value); }
                if (vals.Count == 0) { c.Lo = 0; c.Hi = unit * 4; return; }
                double min = vals.Min(), max = vals.Max();
                if (max - min < minSpan) { double mid = (min + max) / 2; min = mid - minSpan / 2; max = mid + minSpan / 2; }
                if (max - min > minSpan * 8) unit *= 2.5;
                c.Lo = Math.Max(0, Math.Floor(min / unit) * unit);
                c.Hi = Math.Ceiling(max / unit) * unit;
                if (c.Hi <= c.Lo) c.Hi = c.Lo + unit;
            }

            string Summary()
            {
                if (tracks.Count == 0) return "";
                var parts = charts.Where(c => c.Lines.Count > 0).Select(c => c.Title + " " + c.Format(c.Lo) + " to " + c.Format(c.Hi));
                return string.Join(". ", parts) + ". Left and Right arrows move through the check.";
            }

            Typeface Face { get { return typeface ?? (typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal)); } }

            FormattedText Format(string text, Brush brush, double size)
            {
                return new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            }

            double Px(double x) { var a = charts[0].Area; return a.Left + a.Width * Math.Max(0, Math.Min(1, x / maxX)); }

            double Py(Chart c, double v)
            {
                double f = (Math.Max(c.Lo, Math.Min(c.Hi, v)) - c.Lo) / (c.Hi - c.Lo);
                return c.Area.Bottom - f * c.Area.Height;
            }

            /// <summary>Lays out the three charts and builds their lines for this size.</summary>
            void Layout(Size size)
            {
                built = size;
                strokes.Clear();
                bands = null;
                // Room on the right for the labels at the ends of the lines; the same for all three, so the axes line up.
                gutterRight = 6;
                foreach (var c in charts) foreach (var l in c.Lines)
                    if (!string.IsNullOrEmpty(l.Label)) gutterRight = Math.Max(gutterRight, Format(l.Label, Brand.Muted, 11).Width + 10);
                double h = (size.Height - AxisBand - ChartGap * (charts.Count - 1)) / charts.Count, y = 0;
                foreach (var c in charts)
                {
                    c.Area = new Rect(gutterLeft, y + TitleBand, Math.Max(1, size.Width - gutterLeft - gutterRight), Math.Max(1, h - TitleBand));
                    y += h + ChartGap;
                }

                // Seconds that weren't game time: grey bands across all three charts (one check only).
                if (!compare && tracks.Count == 1)
                {
                    var t = tracks[0];
                    var group = new GeometryGroup();
                    for (int i = 0; i < t.X.Length; i++)
                    {
                        if (t.Counted[i]) continue;
                        int j = i;
                        while (j + 1 < t.X.Length && !t.Counted[j + 1] && t.X[j + 1] - t.X[j] <= 2) j++;
                        double x0 = Px(t.X[i] - 0.5), x1 = Px(t.X[j] + 0.5);
                        foreach (var c in charts) group.Children.Add(new RectangleGeometry(new Rect(x0, c.Area.Top, Math.Max(1, x1 - x0), c.Area.Height)));
                        i = j;
                    }
                    group.Freeze();
                    bands = group;
                }

                foreach (var c in charts)
                    foreach (var l in c.Lines)
                    {
                        // Pens are not frozen: that would freeze the shared brand brushes, which change colour with the theme.
                        var pen = new Pen(l.Brush, 2) { LineJoin = PenLineJoin.Round };
                        if (l.Dashed) pen.DashStyle = new DashStyle(new double[] { 2.5, 1.5 }, 0);
                        var counted = Line(c, l, true);
                        if (counted != null) strokes.Add(Tuple.Create(counted, pen));
                        if (!compare)
                        {
                            var idle = Line(c, l, false);
                            if (idle != null) strokes.Insert(0, Tuple.Create(idle, new Pen(Brand.Muted, 1.5) { LineJoin = PenLineJoin.Round }));
                        }
                    }
            }

            /// <summary>
            /// The line's game-time stretches, or the grey ones in between (which reach the game-time points next to them, so
            /// the line has no holes). A missing value or a missed second breaks it: gaps are never filled in.
            /// </summary>
            Geometry Line(Chart c, Series l, bool counted)
            {
                var t = l.T;
                int n = t.S.Length;
                var geo = new StreamGeometry();
                bool any = false;
                using (var g = geo.Open())
                {
                    bool open = false;
                    double lastX = double.NaN;
                    for (int i = 0; i < n; i++)
                    {
                        var v = l.Get(t.S[i]);
                        bool mine = compare || (counted ? t.Counted[i] : !t.Counted[i] || (i > 0 && !t.Counted[i - 1]) || (i + 1 < n && !t.Counted[i + 1]));
                        bool keep = v.HasValue && mine;
                        if (!keep || (open && t.X[i] - lastX > 2)) { open = false; if (!keep) continue; }
                        var p = new Point(Px(t.X[i]), Py(c, v.Value));
                        if (!open) { g.BeginFigure(p, false, false); open = true; any = true; }
                        else g.LineTo(p, true, true);
                        lastX = t.X[i];
                    }
                }
                if (!any) return null;
                geo.Freeze();
                return geo;
            }

            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight;
                if (w < 120 || h < 120) return;
                dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // the whole area takes the mouse
                if (tracks.Count == 0 || tracks.All(t => t.X.Length == 0))
                {
                    var none = Format("No readings", Brand.Muted, 13);
                    dc.DrawText(none, new Point((w - none.Width) / 2, (h - none.Height) / 2));
                    return;
                }
                if (built != new Size(w, h)) Layout(new Size(w, h));

                var hair = new Pen(Brand.Muted, 1);
                var grid = new Pen(Brand.Muted, 1) { DashStyle = new DashStyle(new double[] { 2, 4 }, 0) };
                if (bands != null) { dc.PushOpacity(0.16); dc.DrawGeometry(Brand.Muted, null, bands); dc.Pop(); }

                foreach (var c in charts)
                {
                    var a = c.Area;
                    dc.DrawText(Format(c.Title + " · " + c.AxisUnit, Brand.Muted, 12), new Point(a.Left, a.Top - TitleBand));
                    double top = Math.Round(a.Top) + 0.5, mid = Math.Round(a.Top + a.Height / 2) + 0.5, bottom = Math.Round(a.Bottom) + 0.5;
                    dc.PushOpacity(0.25); dc.DrawLine(grid, new Point(a.Left, top), new Point(a.Right, top)); dc.DrawLine(grid, new Point(a.Left, mid), new Point(a.Right, mid)); dc.Pop();
                    dc.PushOpacity(0.5); dc.DrawLine(hair, new Point(a.Left, bottom), new Point(a.Right, bottom)); dc.Pop();
                    Right(dc, c.Lo.ToString("N0", CultureInfo.InvariantCulture), new Point(gutterLeft - 6, bottom));
                    Right(dc, c.Hi.ToString("N0", CultureInfo.InvariantCulture), new Point(gutterLeft - 6, top));
                }

                foreach (var s in strokes) dc.DrawGeometry(null, s.Item2, s.Item1);
                foreach (var c in charts) EndLabels(dc, c);
                Axis(dc);
                DrawCursor(dc);
            }

            /// <summary>Each labelled line's name at its right end, nudged apart so none overlap.</summary>
            void EndLabels(DrawingContext dc, Chart c)
            {
                var labels = new List<Tuple<FormattedText, double>>();
                foreach (var l in c.Lines)
                {
                    if (string.IsNullOrEmpty(l.Label)) continue;
                    double? last = null;
                    for (int i = l.T.S.Length - 1; i >= 0 && !last.HasValue; i--)
                        if (compare || l.T.Counted[i]) last = l.Get(l.T.S[i]);
                    if (!last.HasValue) continue;
                    var ft = Format(l.Label, l.Brush, 11);
                    labels.Add(Tuple.Create(ft, Py(c, last.Value) - ft.Height / 2));
                }
                if (labels.Count == 0) return;
                labels.Sort((p, q) => p.Item2.CompareTo(q.Item2));
                double lineH = labels[0].Item1.Height, top = c.Area.Top - TitleBand / 2, bottom = c.Area.Bottom + 4;
                var ys = labels.Select(p => p.Item2).ToArray();
                // Down from the top so none overlap, then up from the bottom so none fall off the chart.
                for (int i = 0; i < ys.Length; i++) ys[i] = Math.Max(ys[i], i == 0 ? top : ys[i - 1] + lineH);
                for (int i = ys.Length - 1; i >= 0; i--) ys[i] = Math.Min(ys[i], i == ys.Length - 1 ? bottom - lineH : ys[i + 1] - lineH);
                for (int i = 0; i < labels.Count; i++) dc.DrawText(labels[i].Item1, new Point(c.Area.Right + 6, ys[i]));
            }

            /// <summary>Minutes along the bottom: "0", "5", "10 min"; game time when comparing.</summary>
            void Axis(DrawingContext dc)
            {
                var a = charts[charts.Count - 1].Area;
                double minutes = maxX / 60;
                int maxTicks = Math.Max(2, (int)(a.Width / 64));
                double step = new[] { 0.5, 1, 2, 5, 10, 15, 20, 30 }.FirstOrDefault(s => minutes / s <= maxTicks);
                if (step <= 0) step = 30;
                int count = (int)Math.Floor(minutes / step + 1e-9);
                double lastRight = double.MinValue;
                for (int i = 0; i <= count; i++)
                {
                    double m = i * step;
                    string text = m.ToString("0.#", CultureInfo.InvariantCulture) + (i == count ? " min" + (compare ? " of game time" : "") : "");
                    var ft = Format(text, Brand.Muted, 11);
                    double x = Px(m * 60), left = Math.Max(0, Math.Min(ActualWidth - ft.Width, i == 0 ? x : x - ft.Width / 2));
                    if (left < lastRight + 8) continue;
                    dc.DrawText(ft, new Point(left, a.Bottom + 3));
                    lastRight = left + ft.Width;
                }
            }

            void DrawCursor(DrawingContext dc)
            {
                if (!cursor.HasValue) return;
                double x = Math.Round(Px(cursor.Value)) + 0.5;
                var pen = new Pen(Brand.Text, 1);
                foreach (var c in charts)
                {
                    dc.PushOpacity(0.55); dc.DrawLine(pen, new Point(x, c.Area.Top), new Point(x, c.Area.Bottom)); dc.Pop();
                    foreach (var l in c.Lines)
                    {
                        int i = l.T.Nearest(cursor.Value, 1.5);
                        var v = i < 0 ? null : l.Get(l.T.S[i]);
                        if (!v.HasValue) continue;
                        var p = new Point(Px(l.T.X[i]), Py(c, v.Value));
                        dc.DrawEllipse(l.Brush, new Pen(Brand.Text, 1), p, 3.5, 3.5);
                    }
                }
            }

            void Right(DrawingContext dc, string text, Point at)
            {
                var ft = Format(text, Brand.Muted, 11);
                dc.DrawText(ft, new Point(at.X - ft.Width, at.Y - ft.Height / 2));
            }

            /// <summary>The values at the cursor: "12:30 · 2,610 MHz · 74 °C · hot spot 86 °C · GPU 96%".</summary>
            public string Readout()
            {
                if (!cursor.HasValue || tracks.Count == 0) return "";
                double at = cursor.Value;
                string time = Clock(at);
                var parts = new List<string>();
                foreach (var t in tracks)
                {
                    int i = t.Nearest(at, 1.5);
                    string values = i < 0 ? "no reading" : Values(t.S[i]) + (compare || t.Counted[i] ? "" : " · not counted");
                    parts.Add(compare ? t.Name + ": " + values : values);
                }
                return compare ? time + " of game time · " + string.Join(" · ", parts) : time + " · " + parts[0];
            }

            static string Clock(double seconds)
            {
                int s = Math.Max(0, (int)Math.Round(seconds));
                return (s / 60).ToString(CultureInfo.InvariantCulture) + ":" + (s % 60).ToString("00", CultureInfo.InvariantCulture);
            }

            static string Values(GpuSample s)
            {
                var en = CultureInfo.InvariantCulture;
                var v = new List<string>();
                if (s.ClockMhz.HasValue) v.Add(s.ClockMhz.Value.ToString("N0", en) + " MHz");
                if (s.TempC.HasValue) v.Add(s.TempC.Value.ToString("0", en) + " °C");
                if (s.HotSpotC.HasValue) v.Add("hot spot " + s.HotSpotC.Value.ToString("0", en) + " °C");
                if (s.Load.HasValue) v.Add("GPU " + s.Load.Value.ToString("0", en) + "%");
                return v.Count == 0 ? "no reading" : string.Join(", ", v);
            }

            void MoveTo(double? x)
            {
                if (x.HasValue) x = Math.Max(0, Math.Min(maxX, x.Value));
                if (Nullable.Equals(x, cursor)) return;
                cursor = x;
                InvalidateVisual();
                CursorChanged?.Invoke();
            }

            // ---- mouse ----

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (charts.Count == 0 || tracks.Count == 0) return;
                var a = charts[0].Area;
                double px = e.GetPosition(this).X;
                if (px < a.Left - 4 || px > a.Right + 4) { if (hovering) { hovering = false; MoveTo(null); } return; }
                hovering = true;
                MoveTo(Math.Round((px - a.Left) / Math.Max(1, a.Width) * maxX));
            }

            protected override void OnMouseLeave(MouseEventArgs e)
            {
                base.OnMouseLeave(e);
                if (!hovering) return;
                hovering = false;
                MoveTo(IsKeyboardFocused ? cursor : null);
            }

            protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
            {
                base.OnMouseLeftButtonDown(e);
                Focus();
            }

            // ---- keyboard: Left/Right step, Ctrl one second, Page Up/Down a minute, Home/End ----

            protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
            {
                base.OnGotKeyboardFocus(e);
                if (!cursor.HasValue && tracks.Count > 0) MoveTo(0);
                else InvalidateVisual();
            }

            protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e)
            {
                base.OnLostKeyboardFocus(e);
                if (!hovering) MoveTo(null);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                if (tracks.Count == 0) return;
                double at = cursor ?? 0, step = (Keyboard.Modifiers & ModifierKeys.Control) != 0 ? 1 : Math.Max(1, Math.Round(maxX / 100));
                switch (e.Key)
                {
                    case Key.Left: at -= step; break;
                    case Key.Right: at += step; break;
                    case Key.PageUp: at -= 60; break;
                    case Key.PageDown: at += 60; break;
                    case Key.Home: at = 0; break;
                    case Key.End: at = maxX; break;
                    default: return;
                }
                e.Handled = true;
                MoveTo(at);
            }

            protected override AutomationPeer OnCreateAutomationPeer() { return new PlotPeer(this); }

            /// <summary>For screen readers: a "chart"; its values are read out from the line under it.</summary>
            sealed class PlotPeer : FrameworkElementAutomationPeer
            {
                public PlotPeer(Plot owner) : base(owner) { }
                protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.Custom; }
                protected override string GetLocalizedControlTypeCore() { return "chart"; }
                protected override string GetClassNameCore() { return "GpuCheckCharts"; }
                protected override bool IsKeyboardFocusableCore() { return true; }
            }
        }
    }
}
