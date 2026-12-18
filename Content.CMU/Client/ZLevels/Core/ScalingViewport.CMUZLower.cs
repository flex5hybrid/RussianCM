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
        public DeepFrame? Deep;

        public void Dispose()
        {
            Target?.Dispose();
            Target = null;
            Region = default;
            View = null;
            Deep = null;
            foreach (ref var layer in Layers.AsSpan())
                layer.Release();
        }
    }

    private struct LowerLayer
    {
        public IRenderTexture? Background;
        public CMUZSceneStamp? Stamp;
        public TimeSpan Updated;
        public TimeSpan RetryAfter;
        public GameTick Tick;

        public IRenderTexture GetBackground(IClyde clyde, Vector2i size)
        {
            if (Background?.Size == size)
                return Background;

            Background?.Dispose();
            return Background = clyde.CreateRenderTarget(size, RenderTargetColorFormat.Rgba8Srgb,
                name: "cmu-z-background");
        }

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
        {
            slice.View = null;
            slice.Deep = null;
        }
    }

    private bool RenderLowerViews(IRenderHandle handle, IClydeViewport source, IEye eye, EntityUid map,
        MapId baseId, MapId weather, int lowest, int highest)
    {
        var projection = source.GetWorldToLocalMatrix();
        var count = PlanLowerRegions(source, lowest, projection);
        if (_zRenderDiagnostics)
        {
            LastZRenderDebugStats.LowerRegions = count;
            // The comparison is one full target per map, even if only the second
            // region reaches that map or its image was restored from a snapshot.
            for (var depth = lowest; depth < 0; depth++)
            {
                if (_zLevels.TryMapOffset(map, depth, out _, out _))
                    LastZRenderDebugStats.FullSizePixels += (long) source.Size.X * source.Size.Y;
            }
        }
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
            var bottom = count == 1 ? lowest : RegionLowestDepth(map, region, lowest, projection, offset);
            var direct = region.Target == source.Size;
            var target = direct ? source : PrepareTarget(source, ref slice.Target, region, "cmu-z-lower");
            var shift = region.CameraShift(eye, source.RenderScale, source.Size);
            var view = new LowerView(region, source.Size, source.RenderScale, eye.Position, eye.Offset,
                eye.Rotation, eye.Scale, eye.DrawLight, bottom, highest, weather, drawWeather, blur,
                _zLevels.OpeningCache.Revision, cacheScenery, adaptive);
            var sameView = slice.View == view;
            var settled = sameView || slice.View == null;
            slice.View = null; // A failed draw must never validate a partial image.
            var area = UIBox2.FromDimensions(Vector2.Zero, region.Target);
            var destination = UIBox2.FromDimensions(region.Origin, region.Extent);
            // Scenery uses up to 8 MiB of per-layer snapshots. Adaptive mode instead needs
            // just one combined deep image per region, even for direct full-resolution views.
            var maxSnapshots = (int) (2097152L / count / region.Pixels);
            var allowCache = !direct && (adaptive || cacheScenery && region.Pixels >= 32768);
            var canReuse = allowCache && sameView;
            var canSave = allowCache && settled;
            var haveImage = false;
            IRenderTexture? restore = null;
            var restoreArea = area;
            var deep = adaptive && bottom < -1 ? CaptureDeepFrame(map, view, projection, offset) : null;
            var previous = slice.Deep;
            slice.Deep = null;
            for (var index = 0; index < slice.Layers.Length; index++)
            {
                if (deep.HasValue && index == 1)
                    continue;
                if (!allowCache || index >= -bottom || index > 0 && (deep.HasValue || -bottom - index > maxSnapshots))
                    slice.Layers[index].Release();
            }

            var first = bottom;
            if (deep is { } next && previous is { } cached && slice.Layers[1].Background is { } image &&
                cached.TryReuse(next, out var displacement))
            {
                restore = image;
                restoreArea = UIBox2.FromDimensions(displacement, region.Target);
                haveImage = true;
                first = -1;
                slice.Deep = cached;
                if (_zRenderDiagnostics)
                {
                    LastZRenderDebugStats.ReusedLowerPasses += cached.Passes;
                    LastZRenderDebugStats.ReusedDeepPasses += cached.Passes;
                }
            }

            for (var depth = first; depth < 0; depth++)
            {
                // Save once, after every deeper map (including non-contiguous stacks)
                // and before drawing any actors on the first floor below.
                if (depth == -1 && first < -1 && haveImage && deep.HasValue)
                {
                    var background = slice.Layers[1].GetBackground(_clyde, region.Target);
                    BlitLower(handle, target.RenderTarget.Texture, background, area, true);
                    slice.Deep = deep;
                }

                ref var layer = ref slice.Layers[-depth - 1];
                if (!_zLevels.TryMapOffset(map, depth, out var lower, out var comp))
                {
                    if (layer.Stamp.HasValue)
                        canReuse = false;
                    layer.Release();
                    continue;
                }

                _zEye.LowestDepth = bottom;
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
                var timed = deep.HasValue && depth < -1;
                var sample = !timed && canSave && mask != null && _timing.FrameStartTime >= layer.RetryAfter &&
                    (depth == -1 || depth - bottom < maxSnapshots);
                var bounds = default(Box2);
                if ((sample || region.Extent != source.Size) && TryGetViewportWorldAabb(target, out bounds) &&
                    region.Extent != source.Size)
                    _zEye.CroppedBounds = bounds;

                CMUZSceneStamp? stamp = null;
                if (sample && bounds.Width > 0 && bounds.Height > 0)
                {
                    stamp = CaptureLowerScene(lower.Value, comp.MapId, bounds, mask!, adaptive);
                    // A busy floor still renders live. Back off from checking whether it
                    // can be cached, instead of walking the same crowd twice every frame.
                    if (!stamp.HasValue || !stamp.Value.Static && layer.Stamp != stamp)
                        layer.RetryAfter = _timing.FrameStartTime + TimeSpan.FromMilliseconds(200);
                }

                // A volatile background forces every nearer layer to draw. Avoid scanning
                // those nearer sprite trees or saving images we cannot reuse.
                canSave &= timed || stamp.HasValue;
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
                    BlitLower(handle, restore.Texture, target.RenderTarget, restoreArea, true);
                    restore = null;
                    restoreArea = area;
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

                BlitLower(handle, target.RenderTarget.Texture, layer.GetBackground(_clyde, region.Target), area, true);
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
