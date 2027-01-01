using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Luna.App.Presentation;

// Simulator-only display coordinates. No gain interpolation or DSP in Presentation.
internal readonly record struct Marker(double Hz, double Db = 0, double Q = 1, bool Enabled = true);

public sealed class BandPlot : FrameworkElement
{
    private static readonly int[] Ticks = [20, 50, 100, 250, 500, 1000, 2000, 5000, 10000, 20000];
    internal Marker[] Points { get; set; } = [];
    internal int Active { get; set; }
    private double Span => Math.Max(1, ActualWidth - 64);
    private double Range => Math.Max(1, ActualHeight - 66);
    private double X(double hz) => 40 + Span * Math.Log10(hz / 20) / 3;
    private double Y(double db) => 28 + Range * (6 - db) / 12;
    internal Point Position(int index) => new(X(Points[index].Hz), Y(Points[index].Db));
    internal Marker At(Point p) => Points[Active] with
    {
        Hz = Math.Round(20 * Math.Pow(1000, Math.Clamp((p.X - 40) / Span, 0, 1))),
        Db = Math.Round(Math.Clamp(6 - 12 * (p.Y - 28) / Range, -6, 6), 1)
    };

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
        var edge = new Pen(Ink("Edge"), 1);
        var outline = new Pen(Ink("Ink"), 1.35);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        void Label(string value, double x, double y, Brush brush)
        {
            var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Consolas"), 13, brush, dpi);
            dc.DrawText(text, new(Math.Clamp(x - text.Width / 2, 0, ActualWidth - text.Width), y - text.Height / 2));
        }

        dc.DrawRectangle(Brushes.Transparent, IsKeyboardFocused ? new Pen(accent, 1) : null, new Rect(RenderSize));
        foreach (int db in new[] { 6, 0, -6 })
        {
            Label(db.ToString("+0;-0;0", CultureInfo.InvariantCulture), 14, Y(db), muted);
            dc.DrawLine(db == 0 ? new Pen(muted, 1) { DashStyle = DashStyles.Dot } : edge,
                new(X(20), Y(db)), new(X(20000), Y(db)));
        }
        foreach (int hz in Ticks)
        {
            double x = X(hz);
            dc.DrawLine(edge, new(x, Y(-6)), new(x, Y(-6) + 5));
            Label(hz >= 1000 ? hz / 1000 + "k" : hz.ToString(CultureInfo.InvariantCulture),
                x, ActualHeight - 15, muted);
        }
        for (int i = 0; i <= Points.Length; i++)
        {
            bool chosen = i == Points.Length;
            if (i == Active) continue;
            int index = chosen ? Active : i;
            var p = Position(index);
            double r = chosen ? 6 : 4;
            dc.DrawEllipse(chosen ? accent : Ink("Paper"), outline, p, r, r);
            if (!Points[index].Enabled)
                dc.DrawLine(outline, p - new Vector(6, -6), p + new Vector(6, -6));
            if (chosen)
                Label(Points[index].Db.ToString("+0.0;-0.0;0.0", Language.GetEquivalentCulture()) + " dB",
                    p.X, p.Y - 18, Ink("Ink"));
        }
    }

    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        InvalidateVisual();
    }
}
