using System;
using Luna.Core;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Automation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Luna.App.Presentation;

public partial class BandEditor : UserControl
{
    private static readonly Marker[] Initial = [new(31), new(63), new(125), new(250), new(500),
        new(1000), new(2000), new(4000), new(8000), new(16000)];
    private sealed record Snapshot(Marker[] Markers, int Index, double Preamp = 0, bool Auto = false);
    private readonly List<Snapshot> undo = [], redo = [];
    private Snapshot? drag, saved;
    private Vector offset;
    private static readonly Marker[] Music = [new(26, 1.6, .65), new(55, 1.8, .75),
        new(110, .3), new(230, -1.1, .8), new(460, .2), new(930, .55),
        new(2000, 2.5, 1.4), new(4100, .7), new(8800, .2), new(16500)];
    // Starting points based on published reviews, neither measured nor heard here. Reviews describe a
    // strong sub-bass and a dip near 3.7 kHz. Games: less rumble, more of the range that carries footsteps.
    private static readonly Marker[] Games = [new(31, -3.5, .7), new(63, -2.5, .8), new(125, -1.5), new(250, -1),
        new(500), new(1000, .5), new(2200, 2), new(3700, 3, 1.6), new(8000, .5), new(16000)];
    // Some weight below, less mud and clearer dialogue.
    private static readonly Marker[] Movies = [new(31, 2, .8), new(63, 1), new(125), new(250, -1.5), new(500, -.5),
        new(1000, .5), new(2500, 1.5), new(3700, 1.5, 1.8), new(8000), new(16000)];
    // Calls and podcasts: speech range only.
    private static readonly Marker[] Speech = [new(31, -6, .6), new(63, -4, .8), new(125, -2), new(250, -1), new(500),
        new(1000, 1), new(2000, 2), new(3700, 2.5, 1.4), new(8000, -1), new(16000, -2)];
    internal static readonly string[] PresetNames = ["Neutral", "Music", "Games", "Movies", "Speech"];
    private static readonly Marker[][] Presets = [Initial, Music, Games, Movies, Speech];
    internal event Action? PresetChanged;
    // Presets as the headset stores them, each with its own preamp.
    private static readonly Lazy<Curve[]> Stored = new(() => [.. Presets.Select(p => Convert(p.Select(Snap), 0))
        .Select(c => c with { Preamp = PreviewResponse.AutoPreamp(c) })]);
    /// <summary>The preset that a headset curve holds, or -1. With another preamp the curve is custom,
    /// so choosing the preset again can set its level.</summary>
    internal static int PresetOf(Curve curve) =>
        // The headset keeps its own frequencies while flat, so any curve without gain is flat there.
        curve.Preamp == 0 && curve.Bands.All(b => b.Gain == 0) ? 0 : Array.IndexOf(Stored.Value, curve);
    private int PresetIndex => source != null ? PresetOf(ToCurve()) :
        Array.FindIndex(Presets, preset => preset.SequenceEqual(Plot.Points));
    /// <summary>The preset shown by the simulator, or -1.</summary>
    internal int DemoPreset => PresetIndex;
    // The device stores gain and Q as multiples of 1/256.
    private static double Snap(double value) => Math.Round(value * 256, MidpointRounding.AwayFromZero) / 256;
    private static Marker Snap(Marker marker) => marker with { Db = Snap(marker.Db), Q = Snap(marker.Q) };
    private bool inDemo;
    private Marker Current => Plot.Points[Plot.Active];
    private double LowGain => source == null ? -6 : Limits.MinGain;
    private double HighGain => source == null ? 6 : Limits.MaxGain;
    private double HighQuality => Current.Shape == Shape.Peak ? Limits.MaxQuality : Limits.MaxShelfQuality;
    private Snapshot Capture() => new((Marker[])Plot.Points.Clone(), Plot.Active, Plot.Preamp, auto);

    private Curve? source;
    private Func<double, double>? confirmed;
    /// <summary>What the equalizer of the shown device can hold.</summary>
    internal EqualizerLimits Limits
    {
        get => Plot.Limits;
        set => Plot.Limits = value;
    }
    private string? owner;
    private bool loading, auto;
    internal event Action<Curve>? Submit;
    internal Curve ToCurve()
    {
        var curve = Convert(Plot.Points, Plot.Preamp);
        return auto ? curve with { Preamp = PreviewResponse.AutoPreamp(curve) } : curve;
    }
    private static Curve Convert(IEnumerable<Marker> points, double preamp) =>
        new([.. points.Select(p => new Filter(p.Shape, (int)p.Hz, p.Q, p.Db))], preamp);
    private static Snapshot Convert(Curve curve, int index) =>
        new(Convert(curve), index, curve.Preamp, curve.Preamp == PreviewResponse.AutoPreamp(curve));
    private static Marker[] Convert(Curve curve) => curve.Bands.Select(b =>
        new Marker(b.Hertz, b.Gain, b.Quality, true, b.Shape)).ToArray();

    internal void LoadHardware(Curve? curve, bool translated, string? device)
    {
        // A draft and its history belong to one device, also if the next one holds the same curve.
        if (device != null && device != owner)
        {
            if (owner != null)
            {
                Forget();
                Attach(null);
            }
            owner = device;
        }
        // A missing or equal readback keeps the unsaved draft. Only a different curve replaces it.
        curve ??= source;
        if (curve == null) return;
        bool replaced = source == null || source != curve;
        if (!replaced && !translated) return;
        if (replaced && source != null && ToCurve() == curve)
        {
            // The device confirmed this draft. Undo can still bring back the previous curve.
            Attach(curve);
            replaced = false;
        }
        loading = true;
        try
        {
            if (translated || FilterBox.ItemsSource == null)
                FilterBox.ItemsSource = new[] { FindResource("LowShelf"), FindResource("Peak"), FindResource("HighShelf") };
            if (replaced)
            {
                int index = source == null ? 6 : Plot.Active;
                Forget();
                Attach(curve);
                Restore(Convert(curve, index));
            }
            else Refresh();
        }
        finally { loading = false; }
    }

    private void Forget()
    {
        Abort();
        saved = null;
        undo.Clear();
        redo.Clear();
    }

    private void Attach(Curve? curve)
    {
        source = curve;
        confirmed = curve == null ? null : PreviewResponse.Calculate(Convert(curve), curve.Preamp);
        Plot.Physical = curve != null;
        HardwareStrip.Visibility = curve != null ? Visibility.Visible : Visibility.Collapsed;
        EnabledBand.Visibility = curve == null ? Visibility.Visible : Visibility.Collapsed;
    }

    internal void Stage(Curve curve)
    {
        if (source == null) return;
        Abort();
        if (ToCurve() == curve) return;
        Record(Capture());
        Restore(Convert(curve, Plot.Active));
    }

    private void FilterChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || source == null || FilterBox.SelectedIndex < 0) return;
        var shape = (Shape)(FilterBox.SelectedIndex + 1);
        if (!Limits.Shapes.Contains(shape))
        {
            Refresh();
            Error.Text = (string)FindResource("NotFitting");
            Error.Visibility = Visibility.Visible;
            return;
        }
        if (shape != Shape.Peak && Current.Q > Limits.MaxShelfQuality)
        {
            Refresh();
            Error.Text = (string)FindResource("ShelfQ");
            Error.Visibility = Visibility.Visible;
            return;
        }
        Change(Current with { Shape = shape });
    }

    public BandEditor()
    {
        InitializeComponent();
        SizeChanged += (_, _) =>
        {
            bool narrow = ActualWidth < 710;
            Grid.SetRow(Tools, narrow ? 1 : 0);
            Grid.SetRow(Actions, narrow ? 1 : 0);
        };
        Restore(new((Marker[])Initial.Clone(), 6));
        IsEnabledChanged += (_, _) => { if (!IsEnabled) Abort(); };
        IsVisibleChanged += (_, _) => { if (!IsVisible) Abort(); };
    }

    internal void RefreshTheme() => Plot.InvalidateVisual();

    internal void Sync(bool simulation, bool translated)
    {
        if (simulation != inDemo)
        {
            inDemo = simulation;
            Forget();
            Attach(null);
            Restore(new((Marker[])(simulation ? Music : Initial).Clone(), 6));
        }
        else if (translated) Refresh();
    }

    private void Restore(Snapshot value)
    {
        Plot.Replace();
        Plot.Preamp = value.Preamp;
        auto = value.Auto;
        Plot.Points = value.Markers;
        Plot.Active = value.Index;
        Refresh();
    }

    private void Refresh()
    {
        var culture = Language.GetEquivalentCulture();
        // Three decimals are enough for a displayed device value to parse back to the same 1/256 step.
        Frequency.Text = Current.Hz.ToString("0", culture);
        Gain.Text = Current.Db.ToString(source == null ? "+0.0;-0.0;0.0" : "+0.0##;-0.0##;0.0", culture);
        Q.Text = Current.Q.ToString(source == null ? "0.00" : "0.00#", culture);
        EnabledBand.IsChecked = Current.Enabled;
        Undo.IsEnabled = undo.Count > 0;
        Redo.IsEnabled = redo.Count > 0;
        bool different = saved != null && !saved.Markers.SequenceEqual(Plot.Points);
        Recall.IsEnabled = different;
        Remember.IsEnabled = saved == null || different;
        Reset.IsEnabled = !Initial.SequenceEqual(Plot.Points);
        Error.Visibility = Visibility.Collapsed;
        Recall.Visibility = different ? Visibility.Visible : Visibility.Collapsed;
        SaveLabel.SetResourceReference(TextBlock.TextProperty, saved == null || different ? "Remember" : "Saved");
        Remember.SetResourceReference(ToolTipProperty, source == null ? "SessionOnly" : "Apply");
        if (source != null)
        {
            var wasLoading = loading;
            loading = true;
            FilterBox.SelectedIndex = (int)Current.Shape - 1;
            loading = wasLoading;
            var draft = ToCurve();
            // A drag reads levels off the plot, so shift the whole curve only after it ends.
            if (drag == null) Plot.Preamp = draft.Preamp;
            Preamp.Text = draft.Preamp.ToString("0.0##", culture);
            AutoPreamp.IsChecked = auto;
            bool dirty = draft != source;
            bool safe = PreviewResponse.Fits(draft), held = Limits.Fits(draft);
            Plot.Reference = dirty ? confirmed : null;
            int louder = dirty ? PreviewResponse.LouderBy(draft, source) : 0;
            Louder.Text = string.Format(culture, (string)FindResource("Louder"), louder);
            Louder.Visibility = louder > 0 ? Visibility.Visible : Visibility.Collapsed;
            Remember.IsEnabled = dirty && safe && held;
            Recall.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
            Recall.IsEnabled = dirty;
            Reset.IsEnabled = draft.Preamp != 0 || draft.Bands.Any(b => b.Gain != 0);
            SaveLabel.SetResourceReference(TextBlock.TextProperty, "Apply");
            if (dirty && !(safe && held))
            {
                Error.Text = (string)FindResource(held ? "Headroom" : "NotFitting");
                Error.Visibility = Visibility.Visible;
            }
        }
        if (source == null) Plot.Reference = null;
        Plot.UpdateResponse();
        AutomationProperties.SetName(Plot, $"{TryFindResource("Band")} {Plot.SelectedBand}, {Frequency.Text} Hz, {Gain.Text} dB, Q {Q.Text}");
        PresetChanged?.Invoke();
    }

    private void Record(Snapshot before)
    {
        if (undo.Count == 64) undo.RemoveAt(0);
        undo.Add(before);
        redo.Clear();
    }

    private void Change(Marker next)
    {
        if (source != null) next = Snap(next);
        if (next != Current)
        {
            if (drag == null) Record(Capture());
            Plot.Points[Plot.Active] = next;
        }
        Refresh();
    }

    private void History(object sender, RoutedEventArgs e)
    {
        Abort();
        var (source, target) = sender == Undo ? (undo, redo) : (redo, undo);
        if (source.Count == 0) return;
        target.Add(Capture());
        var value = source[^1];
        source.RemoveAt(source.Count - 1);
        Restore(value);
    }

    private void RememberClick(object sender, RoutedEventArgs e)
    {
        if (source != null) { Submit?.Invoke(ToCurve()); return; }
        saved = Capture();
        Refresh();
    }

    private void RecallClick(object sender, RoutedEventArgs e)
    {
        if (source != null) { Stage(source); return; }
        if (saved == null) return;
        Record(Capture());
        Restore(new((Marker[])saved.Markers.Clone(), saved.Index));
    }

    private void ResetClick(object sender, RoutedEventArgs e)
    {
        Record(Capture());
        Restore(new(source == null ? (Marker[])Initial.Clone() :
            Plot.Points.Select(p => p with { Db = 0 }).ToArray(), Plot.Active, Auto: source != null));
    }

    internal void SelectPreset(int index)
    {
        if (index < 0 || index >= Presets.Length || index == PresetIndex) return;
        Abort();
        if (source != null && index == 0)
        {
            ResetClick(this, new());
            return;
        }
        Record(Capture());
        var points = (Marker[])Presets[index].Clone();
        if (source != null) points = [.. points.Select(Snap)];
        Restore(new(points, 6, Auto: source != null));
    }

    /// <summary>The draft, if it may be applied without another question.
    /// A large jump in level stays a draft with its hint until Apply.</summary>
    internal Curve? Ready()
    {
        if (source == null || !Remember.IsEnabled) return null;
        var draft = ToCurve();
        return PreviewResponse.LouderBy(draft, source) <= 6 ? draft : null;
    }

    private void AutoToggled(object sender, RoutedEventArgs e)
    {
        // Refresh mirrors the draft into the box. Only a different value is a user action.
        if (AutoPreamp.IsChecked == auto) return;
        Record(Capture());
        auto = !auto;
        Refresh();
    }

    // Controls disabled until a value is valid take no focus, so commit the edited value on any outside press.
    private void LeaveField(object sender, MouseButtonEventArgs e)
    {
        if (Keyboard.FocusedElement is not TextBox { IsMouseOver: false } box || !IsAncestorOf(box)) return;
        if (Commit(box)) Plot.Focus();
        else e.Handled = true; // Do not apply a draft that lacks the rejected value.
    }

    private void BeginMouse(object sender, MouseButtonEventArgs e)
    {
        if (sender is TextBox { IsKeyboardFocused: false } box)
        {
            box.Focus();
            box.SelectAll();
            e.Handled = true;
        }
    }

    private void Toggle(object sender, RoutedEventArgs e) { if (source == null) Change(Current with { Enabled = !Current.Enabled }); }
    private void EnabledToggled(object sender, RoutedEventArgs e)
    {
        // Refresh mirrors the current band into the box. Only a different value is a user action.
        if (EnabledBand.IsChecked != Current.Enabled) Toggle(sender, e);
    }
    // The text menu borrows the focus. The user is still in the field, so its text and selection stay.
    internal static bool IsMenu(IInputElement? element) => element is System.Windows.Controls.ContextMenu or MenuItem;
    private void Begin(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!IsMenu(e.OldFocus)) ((TextBox)sender).SelectAll();
    }
    private void Finish(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (IsMenu(e.NewFocus)) return;
        if (IsEnabled && IsVisible) Commit((TextBox)sender);
        else Refresh();
    }

    private bool Commit(TextBox box)
    {
        bool live = source != null;
        var (low, high, digits) = box == Frequency ? (Limits.MinHertz, Limits.MaxHertz, 0) :
            box == Preamp ? (Limits.MinPreamp, Limits.MaxPreamp, 8) :
            box == Gain ? (LowGain, HighGain, live ? 8 : 1) : (Limits.MinQuality, HighQuality, live ? 8 : 2);
        if (!double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign |
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            || !double.IsFinite(value) || value < low || value > high)
        {
            Refresh();
            Error.Text = FindResource("Range") + "  " + string.Format(Language.GetEquivalentCulture(), "{0} … {1}", low, high);
            Error.Visibility = Visibility.Visible;
            return false;
        }
        value = live && box != Frequency ? Snap(value) : Math.Round(value, digits);
        if (box == Preamp)
        {
            if (Plot.Preamp != value) { Record(Capture()); auto = false; Plot.Preamp = value; }
            Refresh();
            return true;
        }
        Change(box == Frequency ? Current with { Hz = value } :
            box == Gain ? Current with { Db = value } : Current with { Q = value });
        return true;
    }

    private void Shortcut(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        bool shift = mods.HasFlag(ModifierKeys.Shift);
        if (drag != null && e.Key == Key.Tab)
        {
            Abort();
            return;
        }
        if (mods.HasFlag(ModifierKeys.Control) && e.Key is Key.Z or Key.Y)
            History(e.Key == Key.Y || shift ? Redo : Undo, e);
        else if (e.Key == Key.Escape)
        {
            Abort();
            Refresh();
            Plot.Focus();
        }
        else if (drag != null) return;
        else if (Keyboard.FocusedElement is TextBox box && e.Key == Key.Enter)
        {
            if (Commit(box)) Plot.Focus();
        }
        else if (e.OriginalSource == Plot && e.Key is Key.Left or Key.Right or Key.Home or Key.End && !mods.HasFlag(ModifierKeys.Control))
        {
            Plot.Active = e.Key switch
            {
                Key.Home => 0,
                Key.End => Plot.BandCount - 1,
                _ => (Plot.Active + (e.Key == Key.Right ? 1 : -1) + Plot.BandCount) % Plot.BandCount
            };
            Refresh();
        }
        else if (e.OriginalSource == Plot && e.Key == Key.Space) Toggle(this, e);
        else if (e.OriginalSource == Plot && e.Key == Key.Enter) Frequency.Focus();
        else if (e.OriginalSource == Plot && e.Key is Key.Up or Key.Down or Key.Left or Key.Right)
        {
            int step = (shift ? 10 : 1) * (e.Key is Key.Up or Key.Right ? 1 : -1);
            Change(e.Key is Key.Left or Key.Right
                ? Current with { Hz = Math.Clamp(Current.Hz + step, Limits.MinHertz, Limits.MaxHertz) }
                : Current with { Db = Math.Round(Math.Clamp(Current.Db + step / 10d, LowGain, HighGain), 1) });
        }
        else return;
        e.Handled = true;
    }

    private void Pick(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(Plot);
        int index = Plot.Hit(p);
        if (index < 0) return;
        Plot.Focus();
        Plot.Active = index;
        Refresh();
        if (!Plot.CaptureMouse()) return;
        offset = Plot.Position(index) - p;
        drag = Capture();
        e.Handled = true;
    }

    private void Drag(object sender, MouseEventArgs e)
    {
        if (drag == null) return;
        var next = Plot.At(e.GetPosition(Plot) + offset);
        if (next != Current) Change(next);
    }

    private void FinishDrag(object sender, MouseButtonEventArgs e)
    {
        if (drag == null) return;
        Drag(sender, e);
        if (!drag.Markers.SequenceEqual(Plot.Points)) Record(drag);
        drag = null;
        Plot.ReleaseMouseCapture();
        Refresh();
    }

    private void CancelDrag(object sender, MouseEventArgs e) => Abort();

    private void Abort()
    {
        if (drag == null) return;
        var original = drag;
        drag = null;
        Plot.ReleaseMouseCapture();
        Restore(original);
    }

    private void Wheel(object sender, MouseWheelEventArgs e)
    {
        if (drag != null || Plot.Hit(e.GetPosition(Plot)) != Plot.Active) return;
        Plot.Focus();
        Change(Current with { Q = Math.Round(Math.Clamp(Current.Q + Math.Sign(e.Delta) * .1, Limits.MinQuality, HighQuality), 2) });
        e.Handled = true;
    }
}
