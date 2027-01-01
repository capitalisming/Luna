using System;
using System.Linq;
using Luna.App.Presentation;
using Luna.Devices.Moondrop.Audio;

namespace Luna.App;

// The sample rate is a property of the offline preview, never a device claim.
internal static class PreviewResponse
{
    internal static Func<double, double> Calculate(Marker[] points, int exclude = -1)
    {
        var bands = points.Select((p, i) => new EqBand(FilterType.Peak, p.Hz, p.Db, p.Q,
            Enabled: p.Enabled && i != exclude));
        return new Equalizer(new EqPreset("Preview", "Offline", 48000, 0, [.. bands])).At;
    }
}
