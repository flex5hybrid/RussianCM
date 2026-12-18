using Robust.Client.Graphics;
using Robust.Client.Utility;
using Robust.Shared.Graphics;
using Robust.Shared.Utility;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;

namespace Content.Client.CMU14.Particles;

/// <summary>
/// Particles are scaled far from their 32px source: a spark shrinks to a few pixels and a smoke puff stretches over
/// several tiles. Atlas frames are sampled nearest-pixel, which makes both blocky, so particle frames are loaded as
/// their own linear-filtered textures instead.
/// </summary>
public sealed partial class ParticleSystem
{
    [Dependency] private IClyde _clyde = default!;

    private readonly Dictionary<(ResPath, string), Texture[]?> _smoothFrames = new();

    private static readonly TextureLoadParameters SmoothLoad = new()
    {
        SampleParameters = new TextureSampleParameters { Filter = true, WrapMode = TextureWrapMode.None },
    };

    /// <summary>
    /// Linear-filtered copies of an RSI state's south-facing frames, or null to fall back to the atlas frames.
    /// </summary>
    public Texture[]? GetSmoothFrames(ResPath rsiPath, string state, Vector2i size, int frameCount)
    {
        if (_smoothFrames.TryGetValue((rsiPath, state), out var cached))
            return cached;

        Texture[]? frames = null;
        try
        {
            if (_resourceCache.TryContentFileRead(rsiPath / $"{state}.png", out var stream))
            {
                using (stream)
                using (var sheet = Image.Load<Rgba32>(stream))
                {
                    frames = SliceSmooth(sheet, size, frameCount);
                }
            }
        }
        catch (Exception e)
        {
            Log.Warning($"Failed to load smooth particle frames for {rsiPath} state {state}: {e.Message}");
            frames = null;
        }

        _smoothFrames[(rsiPath, state)] = frames;
        return frames;
    }

    private Texture[]? SliceSmooth(Image<Rgba32> sheet, Vector2i size, int frameCount)
    {
        var columns = sheet.Width / size.X;
        if (columns <= 0 || frameCount <= 0 || (frameCount + columns - 1) / columns * size.Y > sheet.Height)
            return null;

        // Pixels go through GetPixelSpan: the sandbox only whitelists Image<T>'s indexer setter, not its getter.
        var source = sheet.GetPixelSpan();
        var sheetWidth = sheet.Width;
        var frames = new Texture[frameCount];
        for (var f = 0; f < frameCount; f++)
        {
            var ox = f % columns * size.X;
            var oy = f / columns * size.Y;

            // Transparent texels take the frame's average colour so filtering doesn't pull a dark fringe into the edges.
            float r = 0, g = 0, b = 0, weight = 0;
            for (var y = 0; y < size.Y; y++)
            {
                for (var x = 0; x < size.X; x++)
                {
                    var p = source[(oy + y) * sheetWidth + ox + x];
                    var a = p.A / 255f;
                    r += p.R * a;
                    g += p.G * a;
                    b += p.B * a;
                    weight += a;
                }
            }

            var fill = weight > 0
                ? new Rgba32((byte) (r / weight), (byte) (g / weight), (byte) (b / weight), 0)
                : new Rgba32(0, 0, 0, 0);

            using var frame = new Image<Rgba32>(size.X, size.Y);
            var pixels = frame.GetPixelSpan();
            for (var y = 0; y < size.Y; y++)
            {
                for (var x = 0; x < size.X; x++)
                {
                    var p = source[(oy + y) * sheetWidth + ox + x];
                    pixels[y * size.X + x] = p.A == 0 ? fill : p;
                }
            }

            frames[f] = _clyde.LoadTextureFromImage(frame, $"particle {f}", SmoothLoad);
        }

        return frames;
    }
}
