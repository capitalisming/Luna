using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Luna.Core;

namespace Luna.App.Presentation;

// Chart coordinates. The host maps validated snapshots to the response calculator.
internal readonly record struct Marker(double Hz, double Db = 0, double Q = 1, bool Enabled = true, Shape Shape = Shape.Peak);

public sealed class BandPlot : FrameworkElement
{
    private static readonly int[] Ticks = [20, 50, 100, 250, 500, 1000, 2000, 5000, 10000, 20000];
    internal double Preamp { get; set; }
    internal bool Physical { get; set; }
    internal EqualizerLimits Limits { get; set; } = EqualizerLimits.TenBand;
    /// <summary>The curve in the device while the one on screen is only a draft.</summary>
    internal Func<double, double>? Reference { get; set; }
    internal bool Compares => Reference != null;
    internal Marker[] Points { get; set; } = [];
    internal int Active { get; set; }
    private double Span => Math.Max(1, ActualWidth - 64);
    private double Range => Math.Max(1, ActualHeight - 66);
    private double X(double hz) => 40 + Span * Math.Log10(hz / 20) / 3;
    private double limit = 6, scale = 6; // Shown now and after the transition.
    private Func<double, double> response = _ => 0;
    private Func<double, double> others = _ => 0;

    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register("Progress", typeof(double),
        typeof(BandPlot), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender,
            (plot, _) => ((BandPlot)plot).waiting = false));
    // An animation sets its first value only with the next frame. Until then the old picture stays.
    private bool waiting;
    private double Progress => waiting ? 0 : (double)GetValue(ProgressProperty);
    // The picture that a transition starts from: levels on a log grid, the frequency of each dot and the scale.
    private double[] oldLevels = [], oldDots = [];
    private double oldLimit = 6;
    private bool replacing;

    /// <summary>Call before a whole new curve is set. The drawn curve then moves to it.</summary>
    internal void Replace()
    {
        if (Points.Length == 0) return;
        var dots = Points.Select((_, i) => Dot(i)).ToArray();
        oldLevels = [.. Enumerable.Range(0, 513).Select(i => Drawn(20 * Math.Pow(1000, i / 512d)))];
        oldDots = dots;
        oldLimit = limit;
        replacing = true;
    }

    /// <summary>The level on screen now. ResponseAt is where it ends.</summary>
    internal double Drawn(double hz)
    {
        double level = response(hz), t = Progress;
        if (t >= 1 || oldLevels.Length == 0) return level;
        double at = Math.Clamp(Math.Log(hz / 20) / Math.Log(1000) * 512, 0, 512);
        int i = Math.Min((int)at, 511);
        double old = oldLevels[i] + (oldLevels[i + 1] - oldLevels[i]) * (at - i);
        return old + (level - old) * t;
    }

    private double Dot(int index)
    {
        double hz = Points[index].Hz, t = Progress;
        return t >= 1 || index >= oldDots.Length ? hz : oldDots[index] * Math.Pow(hz / oldDots[index], t);
    }

    internal void UpdateResponse()
    {
        waiting = false;
        if (replacing)
        {
            Motion.Run(this, ProgressProperty);
            waiting = HasAnimatedProperties;
        }
        else BeginAnimation(ProgressProperty, null);
        replacing = false;
        response = PreviewResponse.Calculate(Points, Preamp);
        others = PreviewResponse.Calculate(Points, Preamp, Active);
        InvalidateVisual();
    }

    public double ResponseAt(double hz) => response(hz);
    public int BandCount => Points.Length;
    public int SelectedBand => Active + 1;

    private double Y(double db) => 28 + Range * (limit - db) / (2 * limit);
    internal Point Position(int index) => new(X(Points[index].Hz), Y(response(Points[index].Hz)));
    internal Marker At(Point p)
    {
        double hz = Math.Round(20 * Math.Pow(1000, Math.Clamp((p.X - 40) / Span, 0, 1)));
        double gain = limit * (1 - 2 * (p.Y - 28) / Range) - others(hz);
        if (Points[Active].Shape != Shape.Peak) gain *= 2;
        return Points[Active] with { Hz = hz, Db = Points[Active].Enabled
            ? Math.Round(Math.Clamp(gain, Physical ? Limits.MinGain : -6, Physical ? Limits.MaxGain : 6), 1) : Points[Active].Db };
    }

    internal int Hit(Point p)
    {
        int index = -1;
        double best = 14;
        for (int i = 0; i < Points.Length; i++)
        {
            double distance = (p - Position(i)).Length;
            if (distance < best || (distance == best && i == Active))
                (index, best) = (i, distance);
        }
        return index;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (Points.Length == 0 || ActualWidth < 90) return;
        Brush Ink(string key) => (Brush)FindResource(key);
        var muted = Ink("Muted");
        var accent = Ink("Accent");
        var outline = new Pen(Ink("Ink"), 1.35);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string value, double x, double y, Brush brush, double size = 14)
        {
            var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"), size, brush, dpi);
            dc.DrawText(text, new(Math.Clamp(x - text.Width / 2, 0, ActualWidth - text.Width), y - text.Height / 2));
        }

        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        // Include all centre frequencies so even narrow filters meet their handles.
        int count = Math.Clamp((int)Math.Ceiling(Span * dpi), 512, 4096);
        var samples = new Point[count + 1 + Points.Length];
        double peak = 0, t = Progress;
        for (int i = 0; i < samples.Length; i++)
        {
            double hz = i <= count ? 20 * Math.Pow(1000, (double)i / count) : Dot(i - count - 1);
            // The scale follows the final curve, or it would jump on the way.
            peak = Math.Max(peak, Math.Abs(response(hz)));
            if (Reference != null) peak = Math.Max(peak, Math.Abs(Reference(hz)));
            samples[i] = new(X(hz), Drawn(hz));
        }
        Array.Sort(samples, (a, b) => a.X.CompareTo(b.X));
        if (!IsMouseCaptured) scale = Math.Max(6, Math.Ceiling((peak - .000001) / 3) * 3);
        limit = t < 1 ? oldLimit + (scale - oldLimit) * t : scale;
        foreach (double db in new[] { limit, 0, -limit })
            Label(db.ToString("+0;-0;0", CultureInfo.InvariantCulture), 15, Y(db), muted);
        dc.DrawLine(new Pen(muted, .7) { DashStyle = new DashStyle(new[] { 2d, 5d }, 0) },
            new(X(20), Y(0)), new(X(20000), Y(0)));
        foreach (int hz in Ticks)
            Label(hz >= 1000 ? hz / 1000 + "k" : hz.ToString(CultureInfo.InvariantCulture),
                X(hz), ActualHeight - 14, muted);
        StreamGeometry Line(IReadOnlyList<Point> points)
        {
            var line = new StreamGeometry();
            using (var path = line.Open())
            {
                path.BeginFigure(new(points[0].X, Y(points[0].Y)), false, false);
                for (int i = 1; i < points.Count; i++) path.LineTo(new(points[i].X, Y(points[i].Y)), true, true);
            }
            line.Freeze();
            return line;
        }
        var curve = Line(samples);
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        if (Reference != null)
        {
            dc.PushOpacity(SystemParameters.HighContrast ? 1 : .5);
            dc.DrawGeometry(null, new Pen(muted, 1) { DashStyle = SystemParameters.HighContrast ? DashStyles.Dash : DashStyles.Solid },
                Line([.. Enumerable.Range(0, 513).Select(i => 20 * Math.Pow(1000, i / 512d)).Select(hz => new Point(X(hz), Reference(hz)))]));
            dc.Pop();
            Label((string)FindResource("OnDevice"), ActualWidth, 9, muted, 12);
        }
        dc.DrawGeometry(null, new Pen(Ink("Ink"), 1.05), curve);
        for (int i = 0; i <= Points.Length; i++)
        {
            bool chosen = i == Points.Length;
            if (i == Active) continue;
            int index = chosen ? Active : i;
            var p = new Point(X(Dot(index)), Y(Drawn(Dot(index))));
            double r = chosen ? 6 : 4;
            if (chosen && IsKeyboardFocused) dc.DrawEllipse(null, new Pen(accent, 1), p, 11, 11);
            dc.DrawEllipse(chosen ? accent : Ink("Panel"), outline, p, r, r);
            if (!Points[index].Enabled)
                dc.DrawLine(outline, p - new Vector(6, -6), p + new Vector(6, -6));
            if (!chosen) continue;
            // The dashed line would strike the text through.
            double y = p.Y - 22;
            if (Math.Abs(y - Y(0)) < 12) y = Y(0) - 12;
            Label(Points[index].Db.ToString("+0.0;-0.0;0.0", Language.GetEquivalentCulture()) + (Language.IetfLanguageTag.StartsWith("ru", StringComparison.Ordinal) ? " дБ" : " dB"),
                p.X, y, Ink("Ink"));
        }
        dc.Pop();
    }

    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }
}
