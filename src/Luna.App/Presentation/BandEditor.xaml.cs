using System;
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
    private sealed record Snapshot(Marker[] Markers, int Index);
    private readonly List<Snapshot> undo = [], redo = [];
    private Snapshot? drag, saved;
    private Vector offset;
    private static readonly Marker[] Studio = [new(26, 1.6, .65), new(55, 1.8, .75),
        new(110, .3), new(230, -1.1, .8), new(460, .2), new(930, .55),
        new(2000, 2.5, 1.4), new(4100, .7), new(8800, .2), new(16500)];
    internal event Action? PresetChanged;
    internal int PresetIndex => Studio.SequenceEqual(Plot.Points) ? 0 : Initial.SequenceEqual(Plot.Points) ? 1 : 2;
    private bool inDemo;
    private Marker Current => Plot.Points[Plot.Active];
    private Snapshot Capture() => new((Marker[])Plot.Points.Clone(), Plot.Active);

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
            Abort();
            saved = null;
            undo.Clear();
            redo.Clear();
            Restore(new((Marker[])(simulation ? Studio : Initial).Clone(), 6));
        }
        else if (translated) Refresh();
    }

    private void Restore(Snapshot value)
    {
        Plot.Points = value.Markers;
        Plot.Active = value.Index;
        Refresh();
    }

    private void Refresh()
    {
        var culture = Language.GetEquivalentCulture();
        Frequency.Text = Current.Hz.ToString("0", culture);
        Gain.Text = Current.Db.ToString("+0.0;-0.0;0.0", culture);
        Q.Text = Current.Q.ToString("0.00", culture);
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
        saved = Capture();
        Refresh();
    }

    private void RecallClick(object sender, RoutedEventArgs e)
    {
        if (saved == null) return;
        Record(Capture());
        Restore(new((Marker[])saved.Markers.Clone(), saved.Index));
    }

    private void ResetClick(object sender, RoutedEventArgs e)
    {
        Record(Capture());
        Restore(new((Marker[])Initial.Clone(), Plot.Active));
    }

    internal void SelectPreset(int index)
    {
        if (index is < 0 or > 1 || index == PresetIndex) return;
        Abort();
        Record(Capture());
        Restore(new((Marker[])(index == 0 ? Studio : Initial).Clone(), 6));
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

    private void Toggle(object sender, RoutedEventArgs e) => Change(Current with { Enabled = !Current.Enabled });
    private void Begin(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();
    private void Finish(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (IsEnabled && IsVisible) Commit((TextBox)sender);
        else Refresh();
    }

    private bool Commit(TextBox box)
    {
        var (low, high, digits) = box == Frequency ? (20d, 20000d, 0) :
            box == Gain ? (-6d, 6d, 1) : (0.1, 10d, 2);
        if (!double.TryParse(box.Text.Trim().Replace(',', '.'), NumberStyles.AllowLeadingSign |
            NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            || !double.IsFinite(value) || value < low || value > high)
        {
            Refresh();
            Error.Text = FindResource("Range") + "  " + string.Format(Language.GetEquivalentCulture(), "{0} … {1}", low, high);
            Error.Visibility = Visibility.Visible;
            return false;
        }
        value = Math.Round(value, digits);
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
                ? Current with { Hz = Math.Clamp(Current.Hz + step, 20, 20000) }
                : Current with { Db = Math.Round(Math.Clamp(Current.Db + step / 10d, -6, 6), 1) });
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
        Change(Current with { Q = Math.Round(Math.Clamp(Current.Q + Math.Sign(e.Delta) * .1, .1, 10), 2) });
        e.Handled = true;
    }
}
