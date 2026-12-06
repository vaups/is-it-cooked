// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;

namespace IsItCooked.Components
{
    /// <summary>
    /// The last two minutes of one sensor as a line, with its lowest and highest value. Drawn directly (no chart library);
    /// the colours are the brand brushes, so it follows the theme.
    /// </summary>
    public sealed class LiveGraph : FrameworkElement
    {
        double[] values = new double[0];
        Func<double, string> format = v => v.ToString("0.#", CultureInfo.CurrentCulture);
        string caption = "";
        Typeface typeface;

        public LiveGraph()
        {
            MinHeight = 120;
            SnapsToDevicePixels = true;
            AutomationProperties.SetName(this, "Graph");
        }

        /// <summary>Shows <paramref name="history"/> (oldest first) for <paramref name="reading"/>.</summary>
        public void Show(Reading reading, double[] history)
        {
            values = history ?? new double[0];
            if (reading != null)
            {
                format = v => reading.Fmt(v);
                caption = (reading.Name ?? "") + (string.IsNullOrEmpty(reading.Device) ? "" : " - " + reading.Device);
            }
            else caption = "";
            AutomationProperties.SetName(this, values.Length == 0 ? "Graph: waiting for readings"
                : "Graph of " + caption + ": now " + format(values[values.Length - 1]) + ", lowest " + format(values.Min()) + ", highest " + format(values.Max()));
            InvalidateVisual();
        }

        public string Caption { get { return caption; } }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 40 || h < 40) return;
            if (typeface == null) typeface = new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));   // so the whole area is hit-testable

            const double top = 22, bottom = 6, left = 0;
            double plotH = h - top - bottom;
            // Pens are not frozen: freezing would freeze the shared brand brush, which must stay changeable for theme switches.
            var grid = new Pen(Brand.Muted, 1) { DashStyle = new DashStyle(new double[] { 2, 4 }, 0) };
            for (int i = 0; i <= 2; i++)
            {
                double y = Math.Round(top + plotH * i / 2) + 0.5;
                dc.PushOpacity(0.35);
                dc.DrawLine(grid, new Point(left, y), new Point(w, y));
                dc.Pop();
            }

            if (values.Length == 0)
            {
                Text(dc, "Waiting for readings...", Brand.Muted, 13, new Point(w / 2, top + plotH / 2), dip, center: true);
                return;
            }

            double min = values.Min(), max = values.Max();
            double lo = min, hi = max;
            if (hi - lo < 1) { double mid = (hi + lo) / 2; lo = mid - 1; hi = mid + 1; }
            double pad = (hi - lo) * 0.1; lo -= pad; hi += pad;

            const int capacity = 120;
            double step = w / (capacity - 1);
            double x0 = w - step * (values.Length - 1);
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                for (int i = 0; i < values.Length; i++)
                {
                    var p = new Point(x0 + step * i, top + plotH * (1 - (values[i] - lo) / (hi - lo)));
                    if (i == 0) g.BeginFigure(p, false, false); else g.LineTo(p, true, true);
                }
            }
            geo.Freeze();
            var line = new Pen(Brand.Accent, 2) { LineJoin = PenLineJoin.Round };
            dc.DrawGeometry(null, line, geo);

            string label = "Now " + format(values[values.Length - 1]) + "    lowest " + format(min) + "    highest " + format(max) + "    (last " + values.Length + " s)";
            Text(dc, label, Brand.Muted, 12, new Point(0, 0), dip, center: false);
        }

        void Text(DrawingContext dc, string text, Brush brush, double size, Point at, double dip, bool center)
        {
            var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, typeface, size, brush, dip);
            if (center) at = new Point(at.X - ft.Width / 2, at.Y - ft.Height / 2);
            dc.DrawText(ft, at);
        }
    }
}
