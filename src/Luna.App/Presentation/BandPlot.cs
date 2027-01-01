using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Luna.App.Presentation;

// Chart coordinates. The host maps validated snapshots to the response calculator.
internal readonly record struct Marker(double Hz, double Db = 0, double Q = 1, bool Enabled = true, Luna.Core.Shape Shape = Luna.Core.Shape.Peak);

public sealed class BandPlot : FrameworkElement
{
    private static readonly int[] Ticks = [20, 50, 100, 250, 500, 1000, 2000, 5000, 10000, 20000];
    internal double Preamp { get; set; }
    internal bool Physical { get; set; }
    internal Marker[] Points { get; set; } = [];
    internal int Active { get; set; }
    private double Span => Math.Max(1, ActualWidth - 64);
    private double Range => Math.Max(1, ActualHeight - 66);
    private double X(double hz) => 40 + Span * Math.Log10(hz / 20) / 3;
    private double limit = 6;
    private Func<double, double> response = _ => 0;
    private Func<double, double> others = _ => 0;

    internal void UpdateResponse()
    {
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
        if (Points[Active].Shape != Luna.Core.Shape.Peak) gain *= 2;
        return Points[Active] with { Hz = hz, Db = Points[Active].Enabled
            ? Math.Round(Math.Clamp(gain, Physical ? -18 : -6, Physical ? 12 : 6), 1) : Points[Active].Db };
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
        void Label(string value, double x, double y, Brush brush)
        {
            var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI Variable Text"), 14, brush, dpi);
            dc.DrawText(text, new(Math.Clamp(x - text.Width / 2, 0, ActualWidth - text.Width), y - text.Height / 2));
        }

        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        // Include all centre frequencies so even narrow filters meet their handles.
        int count = Math.Clamp((int)Math.Ceiling(Span * dpi), 512, 4096);
        var samples = new Point[count + 1 + Points.Length];
        double peak = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double hz = i <= count ? 20 * Math.Pow(1000, (double)i / count) : Points[i - count - 1].Hz;
            double db = response(hz);
            peak = Math.Max(peak, Math.Abs(db));
            samples[i] = new(X(hz), db);
        }
        Array.Sort(samples, (a, b) => a.X.CompareTo(b.X));
        if (!IsMouseCaptured) limit = Math.Max(6, Math.Ceiling((peak - .000001) / 3) * 3);
        foreach (double db in new[] { limit, 0, -limit })
            Label(db.ToString("+0;-0;0", CultureInfo.InvariantCulture), 15, Y(db), muted);
        dc.DrawLine(new Pen(muted, .7) { DashStyle = new DashStyle(new[] { 2d, 5d }, 0) },
            new(X(20), Y(0)), new(X(20000), Y(0)));
        foreach (int hz in Ticks)
            Label(hz >= 1000 ? hz / 1000 + "k" : hz.ToString(CultureInfo.InvariantCulture),
                X(hz), ActualHeight - 14, muted);
        var curve = new StreamGeometry();
        using (var path = curve.Open())
        {
            path.BeginFigure(new(samples[0].X, Y(samples[0].Y)), false, false);
            for (int i = 1; i < samples.Length; i++)
                path.LineTo(new(samples[i].X, Y(samples[i].Y)), true, true);
        }
        curve.Freeze();
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.DrawGeometry(null, new Pen(Ink("Ink"), 1.05), curve);
        for (int i = 0; i <= Points.Length; i++)
        {
            bool chosen = i == Points.Length;
            if (i == Active) continue;
            int index = chosen ? Active : i;
            var p = Position(index);
            double r = chosen ? 6 : 4;
            if (chosen && IsKeyboardFocused) dc.DrawEllipse(null, new Pen(accent, 1), p, 11, 11);
            dc.DrawEllipse(chosen ? accent : Ink("Panel"), outline, p, r, r);
            if (!Points[index].Enabled)
                dc.DrawLine(outline, p - new Vector(6, -6), p + new Vector(6, -6));
            if (chosen)
                Label(Points[index].Db.ToString("+0.0;-0.0;0.0", Language.GetEquivalentCulture()) + (Language.IetfLanguageTag.StartsWith("ru", StringComparison.Ordinal) ? " дБ" : " dB"),
                    p.X, p.Y - 22, Ink("Ink"));
        }
        dc.Pop();
    }

    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }
}
