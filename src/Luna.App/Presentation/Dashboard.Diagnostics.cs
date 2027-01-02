using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Luna.Devices.Inspection;

namespace Luna.App.Presentation;

// Makes a report about one device that the user picks. It is shown in full and saved only where the user chooses.
public partial class Dashboard
{
    private IDiagnosticInspector? Diagnostics => host.Diagnostics;
    /// <summary>Asks for a file: extension. Null if the user cancels.</summary>
    internal Func<string, string?> PickReportFile { get; set; } = extension =>
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
            { FileName = "Luna device report", DefaultExt = extension, Filter = $"*{extension}|*{extension}" };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    };
    private bool CanInspect => Diagnostics != null || !host.IsSimulator;

    private CancellationTokenSource? inspection;
    private InspectionResult? result;

    private void LeaveInspector()
    {
        InspectorPage.Visibility = Visibility.Collapsed;
        ClearInspector();
    }

    private void ClearInspector()
    {
        inspection?.Cancel();
        inspection = null;
        result = null;
        UnknownList.Children.Clear();
        InspectStatus.Text = "";
        InspectButton.IsEnabled = true;
        ReportPanel.Visibility = InspectCancel.Visibility = Visibility.Collapsed;
        ReportText.Clear();
    }

    /// <summary>Runs one search or inspection. Nothing of it is shown once the page was left.</summary>
    private async Task WorkAsync(Func<CancellationToken, Task> work)
    {
        inspection?.Cancel();
        using var source = new CancellationTokenSource();
        inspection = source;
        InspectButton.IsEnabled = UnknownList.IsEnabled = false;
        ReportPanel.Visibility = Visibility.Collapsed;
        InspectCancel.Visibility = Visibility.Visible;
        try { await work(source.Token); }
        catch (OperationCanceledException) { if (inspection == source) InspectStatus.Text = T("InspectCancelled"); }
        catch (Exception error) when (error is not OutOfMemoryException) { if (inspection == source) InspectStatus.Text = T("InspectFailed"); }
        finally
        {
            if (inspection == source)
            {
                inspection = null;
                InspectButton.IsEnabled = true;
                InspectCancel.Visibility = Visibility.Collapsed;
            }
            UnknownList.IsEnabled = inspection == null;
        }
    }

    private void CancelInspection(object sender, RoutedEventArgs e) => inspection?.Cancel();

    private Task DiscoverAsync(IDiagnosticInspector inspector) => WorkAsync(async token =>
    {
        UnknownList.Children.Clear();
        InspectStatus.Text = T("InspectBusy");
        var found = await inspector.DiscoverAsync(token);
        token.ThrowIfCancellationRequested();
        foreach (var target in found) UnknownList.Children.Add(RowFor(inspector, target));
        InspectStatus.Text = found.Length == 0 ? T("InspectEmpty") : "";
    });

    private Border RowFor(IDiagnosticInspector inspector, InspectionTarget target)
    {
        string name = target.LocalName + (target.Number > 1 ? " " + target.Number.ToString(Culture) : "");
        var run = new Button { Content = T("InspectRun"), VerticalAlignment = VerticalAlignment.Center, Margin = new(12, 0, 0, 0) };
        AutomationProperties.SetName(run, T("InspectRun") + " " + name);
        run.Click += async (_, _) => await InspectAsync(inspector, target);
        DockPanel.SetDock(run, Dock.Right);
        var detail = new TextBlock { FontSize = 13, TextWrapping = TextWrapping.Wrap,
            Text = string.Join("  ·  ", new[] { T(target.Transport == LinkType.Usb ? "LinkUsb" : "LinkBluetooth"), target.KnownModel }.OfType<string>()) };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var text = new StackPanel { Children = { new TextBlock { Text = name, FontSize = 16, TextWrapping = TextWrapping.Wrap }, detail } };
        return new() { Style = (Style)Resources["Box"], Child = new DockPanel { Children = { run, text } } };
    }

    private Task InspectAsync(IDiagnosticInspector inspector, InspectionTarget target) => WorkAsync(async token =>
    {
        result = null;
        InspectStatus.Text = T("InspectBusy");
        var progress = new Progress<InspectionProgress>(p =>
        {
            // A report can arrive after the result, and progress after the page was left.
            if (!token.IsCancellationRequested && inspection?.Token == token)
                InspectStatus.Text = string.Format(Culture, T("InspectReading"), $"{p.Done}/{p.Total}");
        });
        var next = await inspector.InspectAsync(target, progress, token);
        if (inspection?.Token != token) return;
        result = next;
        ShowReport();
    });

    private void ShowReport()
    {
        if (result is not { } now) return;
        InspectStatus.Text = Words.Find("Inspect" + now.State, host.Settings.Language) ?? T("InspectFailed");
        ReportPanel.Visibility = Show(now.Report != null);
        if (now.Report is not { } prepared) return;
        ReportTitle.Text = prepared.Report.Device.Model ?? T("InspectModel");
        ReportNotes.Text = string.Join("\n", prepared.Report.DiagnosticLimitations
            .Select(l => (l.Section == ReportSection.Device ? "" : Named("R.", l.Section) + ": ") + Named("L.", l.Reason)));
        ReportDetails.Children.Clear();
        foreach (var section in prepared.Sections)
        {
            ReportDetails.Children.Add(new TextBlock { Margin = new(0, 12, 0, 2),
                Text = Named("R.", section.Section) + "  ·  " + Named("S.", section.Status) });
            // The tables are long. Their full content is in the text of the file below.
            var rows = section.Rows.Select(r => (r.Field, r.Value))
                .Concat(section.Tables.Select(t => (t.Field, (string?)t.Rows.Length.ToString(Culture))));
            foreach (var (field, value) in rows)
            {
                var cell = new TextBlock { Text = value ?? T("Missing"), FontFamily = new("Consolas"), TextWrapping = TextWrapping.Wrap };
                if (value == null) cell.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                var label = new TextBlock { Text = Words.Find("F." + field, host.Settings.Language) ?? field, Width = 230, FontSize = 13 };
                label.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                ReportDetails.Children.Add(new DockPanel { Margin = new(0, 2, 0, 2), Children = { label, cell } });
            }
        }
        ReportResult.Text = "";
        if (ReportFormat.Items.Count == 0) ReportFormat.ItemsSource = new[] { "Markdown", "JSON" };
        if (ReportFormat.SelectedIndex < 0) ReportFormat.SelectedIndex = 0;
        ReportText.Text = prepared.Text(Format);
    }

    // A value that a later version of the inspector adds is shown by its key.
    internal string Named<T1>(string prefix, T1 value) where T1 : struct, Enum => Words.Find(prefix + value, host.Settings.Language) ??
        System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private ExportFormat Format => ReportFormat.SelectedIndex == 1 ? ExportFormat.Json : ExportFormat.Markdown;

    private void FormatChanged(object sender, SelectionChangedEventArgs e)
    {
        if (result?.Report is { } prepared) ReportText.Text = prepared.Text(Format);
    }

    private void ToggleDetails(object sender, RoutedEventArgs e) => ReportDetails.Visibility = Show(!ReportDetails.IsVisible);

    private async void SaveReport(object sender, RoutedEventArgs e)
    {
        if (result?.Report is not { } prepared) return;
        var format = Format;
        if (PickReportFile(format == ExportFormat.Json ? ".json" : ".md") is not { } path) return;
        ReportSave.IsEnabled = false;
        try
        {
            var status = await prepared.SaveAsync(path, format, CancellationToken.None);
            if (result?.Report == prepared) ReportResult.Text = T(status switch
            {
                ExportStatus.Saved => "InspectSaved",
                ExportStatus.AccessDenied => "InspectAccessDenied",
                _ => "InspectNotSaved"
            });
        }
        finally { ReportSave.IsEnabled = true; }
    }

    private void TranslateInspector()
    {
        // The list holds texts in the old language, so a new search is simpler than a second way to fill it.
        if (InspectorPage.IsVisible) ClearInspector();
    }
}
