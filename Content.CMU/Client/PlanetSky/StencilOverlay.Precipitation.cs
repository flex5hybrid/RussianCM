using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using Content.Shared.CCVar;
using Content.Shared.CMU14.PlanetSky;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Prototypes;
using Sky = Content.Client.CMU14.PlanetSky.CMUWindSystem.Sky;

namespace Content.Client.Overlays;

public sealed partial class StencilOverlay
{
    // Keep a single bounded batch across all depths. The original stencil belongs to
    // GridStencilSystem and must remain binary for other passes.
    private const int DropBudget = 3072;
    private readonly DrawVertexUV2DColor[] _drops = new DrawVertexUV2DColor[DropBudget * 6];
    private int _dropCount;

    private sealed partial class CachedResources
    {
        public IRenderTexture? Shelter;
        public ShaderInstance? ShelterFilter;
        public ShaderInstance? WeatherShader;

        private void DisposeWeather()
        {
            Shelter?.Dispose();
            ShelterFilter?.Dispose();
            WeatherShader?.Dispose();
        }
    }

    // Work in world units so neither zoom nor a rotated camera changes the penumbra.
    private void PrepareWeather(in OverlayDrawArgs args, Texture blocked)
    {
        var res = _resources.GetForViewport(args.Viewport, static _ => new CachedResources());
        var bounds = args.WorldBounds;
        var metres = Vector2.Max(bounds.Box.Size, Vector2.One);
        var size = new Vector2i(Math.Clamp((int) MathF.Ceiling(metres.X * 6), 8, 512),
            Math.Clamp((int) MathF.Ceiling(metres.Y * 6), 8, 512));
        if (res.Shelter?.Size != size)
        {
            res.Shelter?.Dispose();
            res.Shelter = _clyde.CreateRenderTarget(size, RenderTargetColorFormat.Rgba8Srgb,
                new TextureSampleParameters { Filter = true }, "cmu-shelter");
        }

        var filter = res.ShelterFilter ??= _protoManager.Index<ShaderPrototype>("CMUShelter").InstanceUnique();
        var weather = res.WeatherShader ??= _protoManager.Index<ShaderPrototype>("CMUPrecipitation").InstanceUnique();
        filter.SetParameter("spacing", new Vector2(.24f) / metres);
        var matrix = args.Viewport.GetWorldToLocalMatrix() *
            Matrix3x2.CreateScale((Vector2) size / (Vector2) args.Viewport.Size);
        var handle = args.WorldHandle;
        handle.RenderInRenderTarget(res.Shelter, () =>
        {
            handle.SetTransform(matrix);
            handle.UseShader(filter);
            handle.DrawTextureRect(blocked, bounds);
        }, Color.Transparent);
        weather.SetParameter("shelter", res.Shelter.Texture);
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(weather);
    }

    internal enum Fall : byte { Unknown, Rain, Acid, Ice, Snow, Ash, Cinder, Sand, Grit, Spore, Fallout }

    internal static Fall Phenomenon(string id)
    {
        if (CMUClimate.IsSnow(id))
            return Fall.Snow;

        return id switch
        {
            "CMUWeatherAcidRain" => Fall.Acid,
            "WeatherHail" => Fall.Ice,
            "WeatherRain" or "WeatherStorm" or "RMCTrijentRainLight" => Fall.Rain,
            "CMUWeatherMoltenAshfall" => Fall.Cinder,
            "CMUWeatherSporeCloud" => Fall.Spore,
            "WeatherFallout" or "CMUWeatherRadDust" => Fall.Fallout,
            "CMUWeatherMetalDust" or "RMCBigRedRocks" => Fall.Grit,
            "RMCBigRedDust" or "RMCBigRedSand" or "WeatherSandstorm" or "WeatherSandstormHeavy" => Fall.Sand,
            _ when id.StartsWith("RMCHybrisaRain", StringComparison.Ordinal) ||
                   id.StartsWith("RMCStrataStorm", StringComparison.Ordinal) => Fall.Rain,
            _ when id.StartsWith("WeatherAshfall", StringComparison.Ordinal) ||
                   id.StartsWith("CMUCharonsCrucibleAsh", StringComparison.Ordinal) => Fall.Ash,
            _ => Fall.Unknown,
        };
    }

    internal static float Intensity(string id) => id switch
    {
        "RMCStrataClearsky" => .14f,
        "WeatherAshfall" or "RMCStrataSnowing" or "WeatherSandstorm" => .64f,
        "WeatherRain" or "RMCHybrisaRain" => .78f,
        _ => CMUColonySoundscape.Severity(id),
    };

    private bool DrawPrecipitation(in OverlayDrawArgs args, string id, float alpha, in Sky sky)
    {
        var kind = Phenomenon(id);
        if (kind == Fall.Unknown)
            return false;

        if (alpha <= .001f || kind == Fall.Snow && !_entManager.HasComponent<CMUSnowClimateComponent>(args.MapUid))
            return true;

        _dropCount = 0;
        alpha *= CMUWindSystem.ParticleLight(sky.Night);
        var reduced = _config.GetCVar(CCVars.ReducedMotion);
        var time = sky.Outdoor ? sky.Time : (float) _timing.CurTime.TotalSeconds;
        var (wind, driftDistance) = sky.Outdoor ? (sky.Wind, sky.Drift) : CMUWindSystem.Flow(time, .5f);
        var intensity = Intensity(id) * (kind is Fall.Grit or Fall.Sand ? .58f : 1f);
        var area = args.WorldAABB.Enlarged(1);
        var wet = kind is Fall.Rain or Fall.Acid;
        var sand = kind is Fall.Sand or Fall.Grit;
        var fast = wet || kind == Fall.Ice;
        var tint = kind switch
        {
            Fall.Acid => new Color(.70f, .89f, .53f),
            Fall.Snow => new Color(.94f, .97f, 1f),
            Fall.Ice => new Color(.85f, .93f, .98f),
            Fall.Sand => new Color(.81f, .58f, .35f),
            Fall.Grit => new Color(.64f, .60f, .56f),
            Fall.Spore => new Color(.71f, .80f, .39f),
            Fall.Fallout => new Color(.79f, .76f, .52f),
            Fall.Cinder or Fall.Ash => new Color(.68f, .61f, .54f),
            _ => new Color(.73f, .82f, .88f),
        };

        // Each depth is a continuously advected lattice, with independent jitter and
        // phase per cell. Never multiply current gust speed by total elapsed time.
        var layers = reduced ? 1 : 3;
        var minimum = MathF.Sqrt(area.Width * area.Height * layers / (DropBudget * .72f));
        for (var layer = 0; layer < layers; layer++)
        {
            var depth = .68f + .32f * layer;
            var fall = fast ? 9.8f : sand ? .52f : kind == Fall.Snow ? 1.47f : .69f;
            var drift = sand ? 5.1f : fast ? 2.55f : .97f;
            var speed = depth * (reduced ? .35f : 1f);
            var offset = (driftDistance * drift - new Vector2(0, time * fall)) * speed;
            var axis = Vector2.Normalize(wind * drift - new Vector2(0, fall));
            var cell = Math.Max(minimum, (fast ? .84f : 1.11f) * (.97f + .16f * layer));
            for (var x = (int) MathF.Floor((area.Left - offset.X) / cell); x * cell + offset.X < area.Right; x++)
            for (var y = (int) MathF.Floor((area.Bottom - offset.Y) / cell); y * cell + offset.Y < area.Top; y++)
            {
                var seed = Noise(x, y, 271 + layer);
                if ((seed >> 24) >= intensity * 256f)
                    continue;

                var f = ((seed >> 16) & 255) / 255f;
                var center = (new Vector2(x, y) + Scatter(seed)) * cell + offset;
                var phase = f * 15f + time * speed * (1.2f + (seed & 7) * .13f);
                var flutter = MathF.Sin(phase);
                var direction = axis;
                if (!fast)
                {
                    center += new Vector2(.29f * flutter, .18f * MathF.Cos(phase));
                    if (!sand)
                        direction = new Vector2(MathF.Cos(phase), flutter);
                }

                var width = (.058f + .038f * f) * (.8f + depth * .27f);
                var length = wet ? (.24f + .34f * f) * depth : sand ? (.09f + f * .19f) * depth :
                    width * (kind == Fall.Ice ? 1.68f : 1.2f);
                var value = alpha * (.34f + .21f * f + .085f * flutter) * depth;
                var color = kind == Fall.Cinder && f > .77f ? new Color(1f, .46f, .14f) :
                    (kind is Fall.Ash or Fall.Cinder) && f < .4f ? new Color(.31f, .29f, .28f) : tint;
                var shape = wet ? 2 : kind is Fall.Ash or Fall.Cinder or Fall.Grit ? 4 : 3;
                AddDrop(center, direction, width, length, color.WithAlpha(value), shape);
            }
        }

        if (wet && !reduced)
            DrawSplashes(args.WorldAABB, time, alpha, intensity, tint);
        if (_dropCount > 0)
            args.WorldHandle.DrawPrimitives(DrawPrimitiveTopology.TriangleList, Texture.White, _drops.AsSpan(0, _dropCount));

        return true;
    }

    private void DrawSplashes(Box2 area, float time, float alpha, float intensity, Color tint)
    {
        var cell = Math.Max(1, (int) MathF.Ceiling(MathF.Sqrt(area.Width * area.Height / 384)));
        for (var x = (int) MathF.Floor(area.Left / cell); x * cell < area.Right; x++)
        for (var y = (int) MathF.Floor(area.Bottom / cell); y * cell < area.Top; y++)
        {
            var t = time * 1.52f + (Noise(x, y) & 255) / 256f;
            var epoch = (int) MathF.Floor(t);
            var age = (t - epoch) * 3.4f;
            var seed = Noise(x, y, epoch);
            if (age > 1 || (seed >> 24) > intensity * 200)
                continue;

            var center = (new Vector2(x, y) + Scatter(seed)) * cell;
            AddDrop(center, Vector2.UnitY, .38f, .28f, tint.WithAlpha(.74f * alpha), 5, age);
        }
    }

    private void AddDrop(Vector2 c, Vector2 axis, float width, float length, Color tint, int shape, float age = 0)
    {
        if (_dropCount >= _drops.Length)
            return;

        var x = new Vector2(axis.Y, -axis.X) * (.5f * width);
        var y = axis * (.5f * length);
        var data = new Vector2(shape, age);
        Vertex(c - x - y, new(0, 0));
        Vertex(c + x - y, new(1, 0));
        Vertex(c - x + y, new(0, 1));
        Vertex(c - x + y, new(0, 1));
        Vertex(c + x - y, new(1, 0));
        Vertex(c + x + y, new(1, 1));

        void Vertex(Vector2 p, Vector2 uv) => _drops[_dropCount++] = new(p, uv, tint) { UV2 = data };
    }
}
