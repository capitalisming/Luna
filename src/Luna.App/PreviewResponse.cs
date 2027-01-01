using System;
using System.Linq;
using Luna.App.Presentation;
using Luna.Devices.Moondrop;
using Luna.Devices.Moondrop.Audio;

namespace Luna.App;

// The sample rate is a property of the offline preview, never a device claim.
internal static class PreviewResponse
{
    internal static Func<double, double> Calculate(Marker[] points, double preamp, int exclude = -1)
    {
        var bands = points.Select((p, i) => new EqBand(p.Shape switch
        {
            Core.Shape.LowShelf => FilterType.LowShelf,
            Core.Shape.HighShelf => FilterType.HighShelf,
            _ => FilterType.Peak
        }, p.Hz, p.Db, p.Shape == Core.Shape.Peak ? p.Q : null,
            p.Shape == Core.Shape.Peak ? null : p.Q, p.Enabled && i != exclude));
        return new Equalizer(new EqPreset("Preview", "Offline", 48000, preamp, [.. bands])).At;
    }

    // Same limit as the write guard: one 1/256 dB device step.
    internal static bool Fits(Core.Curve curve) => SoundProfiles.Peak(curve) <= 1d / 256;
    internal static double AutoPreamp(Core.Curve curve) => SoundProfiles.AutoPreamp(curve);
    internal static int LouderBy(Core.Curve draft, Core.Curve current) =>
        (int)Math.Round(SoundProfiles.Loudness(draft) - SoundProfiles.Loudness(current), MidpointRounding.AwayFromZero);
}
