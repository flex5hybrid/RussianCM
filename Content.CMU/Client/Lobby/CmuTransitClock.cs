using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.CMU14.Lobby;

/// <summary>
/// Advance only on rendered frames. Resource loading and UI construction can run updates
/// before the new surface is ever painted. A stall should not eat the entire opening.
/// </summary>
internal struct CmuTransitClock
{
    private TimeSpan? _last;
    public float Age { get; private set; }

    public float Present(TimeSpan now)
    {
        if (_last is { } last)
            Age += Math.Clamp((float) (now - last).TotalSeconds, 0, 0.065f);
        _last = now;
        return Age;
    }

    public static float Ease(float t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }
}

/// <summary>Open the raster from the centre line. No capture or translation of live content.</summary>
internal static class CmuRaster
{
    public static void Reveal(DrawingHandleScreen handle, Vector2 size, float scale,
        float progress, float strength, Color beam)
    {
        if (strength <= 0 || progress >= 1)
            return;

        var half = size.Y * 0.5f;
        var extent = half * CmuTransitClock.Ease(progress);
        var top = half - extent;
        var bottom = half + extent;
        var light = strength * (1 - CmuTransitClock.Ease((progress - 0.65f) / 0.35f));
        var shade = Ink.Void.WithAlpha(0.94f * light);
        handle.DrawRect(new UIBox2(0, 0, size.X, top), shade);
        handle.DrawRect(new UIBox2(0, bottom, size.X, size.Y), shade);
        var veil = strength * 0.49f * (1 - CmuTransitClock.Ease(progress));
        handle.DrawRect(new UIBox2(0, top, size.X, bottom), Ink.Void.WithAlpha(veil));

        for (var side = -1; side <= 1; side += 2)
        {
            var y = half + side * extent;
            for (var band = 0; band < 6; band++)
            {
                var depth = (1 + band * band) * scale;
                handle.DrawRect(new UIBox2(0, y - depth, size.X, y + depth),
                    beam.WithAlpha(light * (band == 0 ? 0.66f : 0.16f / band)));
            }
            for (var i = 1; i <= 10; i++)
            {
                var scan = y - side * i * 5 * scale;
                if (Math.Abs(scan - half) < extent)
                    handle.DrawLine(new Vector2(0, scan), new Vector2(size.X, scan),
                        beam.WithAlpha(light * (11 - i) * 0.024f));
            }
        }
    }
}
