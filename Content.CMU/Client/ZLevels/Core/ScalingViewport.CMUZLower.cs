using Stopwatch = System.Diagnostics.Stopwatch;
using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Shared.CMU14.ZLevels;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    // Save cumulative images, deepest floor first. A live foreground can then render onto a
    // cached background with the original lighting, blur and translucent sprite ordering.
    // The nearest floor already lives in the working viewport. Only deeper images need storage.
    private sealed class LowerSlice : IDisposable
    {
        public CMUZRenderRegion Region;
        public IClydeViewport? Target;
        public readonly LowerLayer[] Layers = new LowerLayer[CMUSharedZLevelsSystem.MaxZLevelsBelowRendering];
        public LowerView? View;

        public void Dispose()
        {
            Target?.Dispose();
            Target = null;
            Region = default;
            View = null;
            foreach (ref var layer in Layers.AsSpan())
                layer.Release();
        }
    }

    private struct LowerLayer
    {
        public IRenderTexture? Background;
        public CMUZSceneStamp? Stamp;
        public TimeSpan Updated;
        public GameTick Tick;

        public void Release()
        {
            Background?.Dispose();
            this = default;
        }
    }

    private readonly record struct LowerView(CMUZRenderRegion Region, Vector2i Size, Vector2 Scale,
        MapCoordinates Position, Vector2 Offset, Angle Rotation, Vector2 Zoom, bool Light, int Lowest, int Highest,
        MapId Weather, bool DrawWeather, float Blur, uint Revision, bool Static, bool Adaptive);

    private void InvalidateLowerFrames()
    {
        foreach (var slice in _lowerSlices)
            slice.View = null;
    }

    private bool RenderLowerViews(IRenderHandle handle, IClydeViewport source, IEye eye, EntityUid map,
        MapId baseId, MapId weather, int lowest, int highest)
    {
        var count = PlanLowerRegions(source, lowest);
        if (_zRenderDiagnostics)
            LastZRenderDebugStats.LowerRegions = count;
        var cacheScenery = _cfg.GetCVar(CMUZRenderSettings.CacheScenery);
        var adaptive = _cfg.GetCVar(CMUZRenderSettings.AdaptiveRefresh);
        var blur = ApplyZLevelBlur && _cfg.GetCVar(CMUZLevelsCVars.BlurEnabled) ? GetZLevelBlurStrength() : 0f;
        var drawWeather = _cfg.GetCVar(CMUZLevelsCVars.WeatherLowerLayers);
        var offset = (-eye.Rotation).ToWorldVec() * CMUClientZLevelsSystem.ZLevelOffset;
        var drew = false;
        for (var i = 0; i < count; i++)
        {
            var slice = _lowerSlices[i];
            var region = slice.Region;
            var direct = region.Target == source.Size;
            var target = direct ? source : PrepareTarget(source, ref slice.Target, region, "cmu-z-lower");
            var shift = region.CameraShift(eye, source.RenderScale, source.Size);
            var view = new LowerView(region, source.Size, source.RenderScale, eye.Position, eye.Offset,
                eye.Rotation, eye.Scale, eye.DrawLight, lowest, highest, weather, drawWeather, blur,
                _zLevels.OpeningCache.Revision, cacheScenery, adaptive);
            var sameView = slice.View == view;
            var settled = sameView || slice.View == null;
            slice.View = null; // A failed draw must never validate a partial image.
            var area = UIBox2.FromDimensions(Vector2.Zero, region.Target);
            var destination = UIBox2.FromDimensions(region.Origin, region.Extent);
            // Limit extra RGBA snapshots to 8 MiB across both regions. On deep wide views
            // draw the uncached portion normally. No secondary target for native direct draws.
            var maxSnapshots = (int) (2097152L / count / region.Pixels);
            var allowCache = !direct && (adaptive || cacheScenery && region.Pixels >= 32768);
            var canReuse = allowCache && sameView;
            var canSave = allowCache && settled;
            var haveImage = false;
            IRenderTexture? restore = null;
            for (var index = 0; index < slice.Layers.Length; index++)
            {
                if (!allowCache || index >= -lowest || index > 0 && -lowest - index > maxSnapshots)
                    slice.Layers[index].Release();
            }

            for (var depth = lowest; depth < 0; depth++)
            {
                ref var layer = ref slice.Layers[-depth - 1];
                if (!_zLevels.TryMapOffset(map, depth, out var lower, out var comp))
                {
                    if (layer.Stamp.HasValue)
                        canReuse = false;
                    layer.Release();
                    continue;
                }

                if (_zRenderDiagnostics && i == 0)
                    LastZRenderDebugStats.FullSizePixels += (long) source.Size.X * source.Size.Y;
                _zEye.LowestDepth = lowest;
                _zEye.Depth = depth;
                _zEye.HighestDepth = highest;
                _zEye.BaseMapId = baseId;
                _zEye.WeatherSourceMapId = weather;
                _zEye.Position = new MapCoordinates(eye.Position.Position, comp.MapId);
                _zEye.DrawFov = false;
                _zEye.DrawLight = eye.DrawLight;
                _zEye.Offset = eye.Offset + offset * depth + shift;
                _zEye.Rotation = eye.Rotation;
                _zEye.Scale = eye.Scale;
                _zEye.VisualZOffset = offset * depth;
                _zEye.BlurCurrentLevel = false;
                _zEye.IsFinalPass = false;
                _zEye.ConfigureVisibleEntityIndicators(false, _zOpeningBounds);
                _zEye.CroppedBounds = null;
                target.Eye = _zEye;
                var mask = _zRenderPlan.FindLowerPass(depth, comp.MapId);
                var sample = canSave && mask != null && (depth == -1 || depth - lowest < maxSnapshots);
                var bounds = default(Box2);
                if ((sample || region.Extent != source.Size) && TryGetViewportWorldAabb(target, out bounds) &&
                    region.Extent != source.Size)
                    _zEye.CroppedBounds = bounds;

                CMUZSceneStamp? stamp = null;
                if (sample && bounds.Width > 0 && bounds.Height > 0)
                {
                    stamp = CaptureLowerScene(lower.Value, comp.MapId, bounds, mask!, adaptive);
                }

                // A volatile background forces every nearer layer to draw. Avoid scanning
                // those nearer sprite trees or saving images we cannot reuse.
                canSave &= stamp.HasValue;
                if (canReuse && stamp is { } current && layer.Stamp == current &&
                    (depth == -1 || layer.Background != null) &&
                    current.Fresh(depth, adaptive, cacheScenery, _timing.CurTick == layer.Tick,
                        _timing.FrameStartTime - layer.Updated))
                {
                    if (_zRenderDiagnostics)
                    {
                        LastZRenderDebugStats.ReusedLowerPasses++;
                        if (current.Static)
                            LastZRenderDebugStats.ReusedStaticPasses++;
                    }
                    restore = layer.Background;
                    haveImage = true;
                    continue;
                }

                // This floor contributes to all nearer snapshots. Rebuild them after any change.
                canReuse = false;
                if (restore != null)
                {
                    BlitLower(handle, restore.Texture, target.RenderTarget, area, true);
                    restore = null;
                }
                target.ClearColor = haveImage ? null : Color.Black;
                var start = _zRenderDiagnostics ? Stopwatch.GetTimestamp() : 0;
                RenderZSpritePass(target, mask);
                haveImage = true;
                if (_zRenderDiagnostics)
                {
                    LastZRenderDebugStats.LowerPassesRendered++;
                    LastZRenderDebugStats.SecondaryPixels += region.Pixels;
                    LastZRenderDebugStats.LowerRenderMs += GetElapsedMilliseconds(start);
                    LastZRenderDebugStats.LowerRenderedDepths.Add(depth);
                }

                layer.Stamp = stamp;
                layer.Tick = _timing.CurTick;
                layer.Updated = _timing.FrameStartTime;
                if (depth == -1 || !stamp.HasValue)
                    continue;

                if (layer.Background?.Size != region.Target)
                {
                    layer.Background?.Dispose();
                    layer.Background = _clyde.CreateRenderTarget(region.Target, RenderTargetColorFormat.Rgba8Srgb,
                        name: "cmu-z-background");
                }
                BlitLower(handle, target.RenderTarget.Texture, layer.Background, area, true);
            }

            if (!haveImage)
                continue;
            if (!direct)
                BlitLower(handle, (restore ?? target.RenderTarget).Texture, source.RenderTarget, destination, !drew);
            slice.View = view;
            drew = true;
        }
        return drew;
    }
}
