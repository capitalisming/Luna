using System.Windows;
using System.Windows.Controls;
using Luna.App;
using Luna.App.Presentation;
using Luna.Core;

namespace Luna.UITests;

internal static class GalleryScenes
{
    internal static async Task RunAsync(Func<DeviceAdapter[], Func<Gallery.Stage, Task>, Task> open)
    {
        var (headset, _) = Gallery.Headset();
        await open([headset], async stage =>
        {
            await stage.Host.SaveCurveAsync("Late night", Ui.Make(-4));
            await stage.Host.SaveCurveAsync("Студия", Ui.Make(-2));
            foreach (var theme in new[] { Theme.Light, Theme.Dark })
            {
                Gallery.Behind(theme == Theme.Light ? "light" : "dark");
                foreach (string language in Preferences.Languages)
                {
                    await stage.Host.ConfigureAsync(stage.Host.Settings with { Language = language, Theme = theme });
                    foreach (string page in new[] { "Device", "Mic", "Profile", "Settings" })
                    {
                        stage.Tab(page + "Tab");
                        await stage.ShootAsync($"{page}-{language}-{theme}".ToLowerInvariant());
                    }
                }
            }
            stage.Tab("DeviceTab");
            await stage.Host.ConfigureAsync(stage.Host.Settings with { Language = "ru" });
            foreach (var theme in new[] { Theme.Light, Theme.Dark })
                foreach (int clear in new[] { 0, 60, 100 })
                {
                    Gallery.Behind("busy");
                    await stage.Host.ConfigureAsync(stage.Host.Settings with { Theme = theme, Transparency = clear });
                    await stage.ShootAsync($"glass-{clear}-{theme}".ToLowerInvariant(), glass: true);
                }
            await stage.Host.ConfigureAsync(stage.Host.Settings with { Transparency = 0 });
            stage.Tab("SettingsTab");
            stage.Get<ScrollViewer>("Scroller").ScrollToEnd();
            await stage.ShootAsync("settings-end-ru-dark");
            stage.Tab("DeviceTab");
            stage.Size(640, 470);
            await stage.ShootAsync("small-ru-dark");
            stage.Size(1380, 840);
            await stage.ShootAsync("large-ru-dark");
        });
        var (iem, _) = Gallery.Iem();
        await open([iem], async stage =>
        {
            foreach (string page in new[] { "Device", "Settings" })
            {
                stage.Tab(page + "Tab");
                await stage.ShootAsync($"iem-{page}".ToLowerInvariant());
            }
        });
        var (two, _) = Gallery.Headset();
        await open([two, Gallery.Wireless().Item1, Gallery.Iem().Item1], async stage =>
        {
            await stage.ShootAsync("several");
            foreach (var theme in new[] { Theme.Light, Theme.Dark })
            {
                Gallery.Behind(theme == Theme.Light ? "light" : "dark");
                await stage.Host.ConfigureAsync(stage.Host.Settings with { Language = "ru", Theme = theme, Transparency = 60 });
                await stage.ShootAsync($"menu-{theme}".ToLowerInvariant(), true, () => stage.Press(stage.Get<Button>("DeviceName")));
                stage.Get<Button>("DeviceName").ContextMenu!.IsOpen = false;
            }
            await stage.Host.ConfigureAsync(stage.Host.Settings with { Transparency = 0 });
            stage.Get<BandEditor>("Editor").Stage(Ui.Make(-6));
            await stage.ShootAsync("draft-dark");
            await stage.Host.ConfigureAsync(stage.Host.Settings with { Theme = Theme.Light });
            await stage.ShootAsync("draft-light");
            stage.Size(640, 470);
            await stage.ShootAsync("draft-small");
            stage.Size(1060, 620);
            stage.Press(stage.Get<Button>("DeviceName"));
            var menu = stage.Get<Button>("DeviceName").ContextMenu!;
            menu.Items.OfType<MenuItem>().Last().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            menu.IsOpen = false;
            stage.Press(stage.Get<Button>("InspectButton"));
            await Task.Delay(50);
            await stage.ShootAsync("inspector-list");
            stage.Press(Ui.Buttons(stage.Get<StackPanel>("UnknownList"))[0]);
            await Task.Delay(50);
            stage.Size(1060, 900);
            await stage.ShootAsync("inspector");
            stage.Size(1060, 620);
            stage.Tab("DeviceTab");
            await stage.Host.SelectDeviceAsync("virtual.tws-1");
            await stage.ShootAsync("tws-read-only");
        });
        var (lost, device) = Gallery.Headset();
        await open([lost], async stage =>
        {
            foreach (var fault in new[] { Fault.LinkLost, Fault.Uncertain })
            {
                device.Fault = fault;
                await stage.Host.RefreshAsync();
                await stage.ShootAsync($"fault-{fault}".ToLowerInvariant());
            }
        });
        await open([], async stage => await stage.ShootAsync("none"));
    }
}
