using System.Windows;
using System.Windows.Interop;

namespace Luna.App.Presentation;

/// <summary>A yes or no question. Enter and Escape both refuse.</summary>
internal sealed partial class Prompt : Window
{
    public Prompt(Dashboard view, string title, string text)
    {
        Resources.MergedDictionaries.Add(view.Resources);
        InitializeComponent();
        Title = Heading.Text = title;
        Message.Text = text;
        if (GetWindow(view) is { IsVisible: true } owner) Owner = owner;
        SourceInitialized += (_, _) => WindowMaterial.Round(new WindowInteropHelper(this).Handle);
    }

    private void Answer(object sender, RoutedEventArgs e) => DialogResult = sender == Yes;
}
