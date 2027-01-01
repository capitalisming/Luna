using System;
using System.Windows;
using System.Windows.Media.Animation;

namespace Luna.App.Presentation;

/// <summary>Short transitions. They follow the Windows setting for animation effects.</summary>
internal static class Motion
{
    internal static Func<bool> Enabled { get; set; } = () => SystemParameters.ClientAreaAnimation;

    /// <summary>Runs from 0 to 1 and then removes the clock, so the property keeps its own value of 1.</summary>
    internal static void Run<T>(T element, DependencyProperty property) where T : UIElement
    {
        element.BeginAnimation(property, null);
        if (!element.IsVisible || !Enabled()) return;
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170))
            { EasingFunction = new QuadraticEase(), FillBehavior = FillBehavior.Stop };
        animation.Completed += (_, _) =>
        {
            // A newer transition may have replaced this one. Its value is still on the way.
            if ((double)element.GetValue(property) == 1) element.BeginAnimation(property, null);
        };
        element.BeginAnimation(property, animation);
    }
}
