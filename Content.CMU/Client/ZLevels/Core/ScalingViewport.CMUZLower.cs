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
    // The nearest floor and any separately cropped stack already live in their viewports.
    private sealed class LowerSlice : IDisposable
    {
        public CMUZRenderRegion Region;
        public IClydeViewport? Target;
        public IClydeViewport? DeepTarget;
        public Box2? DeepBounds;
        public int DeepPasses;
        public int Bottom;
        public readonly LowerLayer[] Layers = new LowerLayer[CMUSharedZLevelsSystem.MaxZLevelsBelowRendering];
        public LowerView? View;
        public DeepFrame? Deep;

        public void TrimSnapshots(bool allowCache, int maxSnapshots, bool timed, int nearestDeep)
        {
            for (var index = 0; index < Layers.Length; index++)
            {
                // Only the shared viewport needs to save a timed image before drawing -1.
                if (timed && DeepTarget == null && index == 1)
                    continue;

                ref var layer = ref Layers[index];
                var inViewport = DeepTarget != null && index == -nearestDeep - 1;
                if (!allowCache || index >= -Bottom || index > 0 && (timed || !inViewport && -Bottom - index > maxSnapshots))
                    layer.Release();
                else if (inViewport && layer.Background != null)
                {
                    layer.Background.Dispose();
                    layer.Background = null;
                }
            }
        }

        public void Dispose()
        {
            Target?.Dispose();
            Target = null;
            DeepTarget?.Dispose();
            DeepTarget = null;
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

    private readonly record struct LowerView(CMUZRenderRegion Region, CMUZRenderRegion DeepRegion,
        Vector2i Size, Vector2 Scale,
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
        // Discovery already resolved each visible map. Grace keeps only the old masks,
        // so recheck map membership before using them on a later frame.
        var nearestDeep = 0;
        for (var depth = lowest; depth < 0; depth++)
        {
            if (_zRenderPlan.BaseOpenings.Bounds.Count == 0 &&
                _zLevels.TryMapOffset(map, depth, out var lower, out var comp))
                _zRenderPlan.SetLowerMap(depth, lower.Value.Owner, comp.MapId);

            if (!_zRenderPlan.MapAt(depth).HasValue)
                continue;
            if (depth < -1)
                nearestDeep = depth;
            if (_zRenderDiagnostics)
                LastZRenderDebugStats.FullSizePixels += (long) source.Size.X * source.Size.Y;
        }
        if (_zRenderDiagnostics)
            LastZRenderDebugStats.LowerRegions = count;
        var cacheScenery = _cfg.GetCVar(CMUZRenderSettings.CacheScenery);
        var adaptive = _cfg.GetCVar(CMUZRenderSettings.AdaptiveRefresh);
        var blur = ApplyZLevelBlur && _cfg.GetCVar(CMUZLevelsCVars.BlurEnabled) ? GetZLevelBlurStrength() : 0f;
        var drawWeather = _cfg.GetCVar(CMUZLevelsCVars.WeatherLowerLayers);
        var offset = (-eye.Rotation).ToWorldVec() * CMUClientZLevelsSystem.ZLevelOffset;
        var geometry = PlanDeepRegions(count, lowest, projection, offset, adaptive);
        var drew = false;
        for (var i = 0; i < count; i++)
        {
            var slice = _lowerSlices[i];
            var region = slice.Region;
            var bottom = slice.Bottom;
            var direct = region.Target == source.Size;
            var foreground = direct ? source : PrepareTarget(source, ref slice.Target, region, "cmu-z-lower");
            var shift = region.CameraShift(eye, source.RenderScale, source.Size);
            var crop = _crop && slice.DeepBounds is { } boundsInTarget
                ? CMUZRenderRegion.FitDeep(region.Target, boundsInTarget, slice.DeepTarget?.Size ?? default)
                : CMUZRenderRegion.Full(region.Target, 1f);
            var separate = crop.Target != region.Target;
            var target = foreground;
            var deepShift = shift;
            if (separate)
            {
                target = PrepareTarget(foreground, ref slice.DeepTarget, crop, "cmu-z-deep");
                deepShift += crop.CameraShift(eye, foreground.RenderScale, region.Target);
            }
            else if (slice.DeepTarget != null)
            {
                slice.DeepTarget.Dispose();
                slice.DeepTarget = null;
            }

            var view = new LowerView(region, crop, source.Size, source.RenderScale, eye.Position, eye.Offset,
                eye.Rotation, eye.Scale, eye.DrawLight, bottom, highest, weather, drawWeather, blur,
                _zLevels.OpeningCache.Revision, cacheScenery, adaptive);
            var sameView = slice.View == view;
            var settled = sameView || slice.View == null;
            slice.View = null; // A failed draw must never validate a partial image.
            var area = UIBox2.FromDimensions(Vector2.Zero, crop.Target);
            var destination = UIBox2.FromDimensions(region.Origin, region.Extent);
            // Scenery uses up to 8 MiB of per-layer snapshots. Adaptive mode instead needs
            // just one combined deep image per region, even for direct full-resolution views.
            var maxSnapshots = (int) (2097152L / count / crop.Pixels);
            var allowCache = !direct && (adaptive || cacheScenery && region.Pixels >= 32768);
            var canReuse = allowCache && sameView;
            var canSave = allowCache && settled;
            var haveImage = false;
            IRenderTexture? restore = null;
            var restoreArea = area;
            var deep = CaptureDeepFrame(slice, view, projection, geometry);
            var previous = slice.Deep;
            slice.Deep = null;
            slice.TrimSnapshots(allowCache, maxSnapshots, deep.HasValue, nearestDeep);

            var first = bottom;
            var saved = separate ? target.RenderTarget : slice.Layers[1].Background;
            if (deep is { } next && previous is { } cached && saved is { } image &&
                cached.TryReuse(next, out var displacement))
            {
                restore = image;
                restoreArea = UIBox2.FromDimensions(displacement + crop.Origin, crop.Target);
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
                // The smaller viewport itself holds the complete deep image. Copy it
                // into the first floor only if that floor actually needs to redraw.
                if (depth == -1 && first < -1 && haveImage)
                {
                    if (separate)
                    {
                        restore = target.RenderTarget;
                        restoreArea = UIBox2.FromDimensions(crop.Origin, crop.Target);
                    }
                    else if (deep.HasValue)
                    {
                        var background = slice.Layers[1].GetBackground(_clyde, region.Target);
                        BlitLower(handle, target.RenderTarget.Texture, background, area, true);
                    }
                    slice.Deep = deep;
                }

                if (depth == -1)
                    target = foreground;
                ref var layer = ref slice.Layers[-depth - 1];
                if (_zRenderPlan.MapAt(depth) is not { } floor)
                {
                    if (layer.Stamp.HasValue)
                        canReuse = false;
                    if (!deep.HasValue || depth != -2)
                        layer.Release();
                    continue;
                }

                _zEye.LowestDepth = bottom;
                _zEye.Depth = depth;
                _zEye.HighestDepth = highest;
                _zEye.BaseMapId = baseId;
                _zEye.WeatherSourceMapId = weather;
                _zEye.Position = new MapCoordinates(eye.Position.Position, floor.Id);
                _zEye.DrawFov = false;
                _zEye.DrawLight = eye.DrawLight;
                _zEye.Offset = eye.Offset + offset * depth + (depth == -1 ? shift : deepShift);
                _zEye.Rotation = eye.Rotation;
                _zEye.Scale = eye.Scale;
                _zEye.VisualZOffset = offset * depth;
                _zEye.BlurCurrentLevel = false;
                _zEye.IsFinalPass = false;
                _zEye.ConfigureVisibleEntityIndicators(false, _zOpeningBounds);
                _zEye.CroppedBounds = null;
                target.Eye = _zEye;
                var mask = _zRenderPlan.FindLowerPass(depth, floor.Id);
                var timed = deep.HasValue && depth < -1;
                var inTarget = depth == -1 || separate && depth == nearestDeep;
                var sample = !timed && canSave && mask != null && _timing.FrameStartTime >= layer.RetryAfter &&
                    (inTarget || depth - bottom < maxSnapshots);
                var bounds = default(Box2);
                var cropped = region.Extent != source.Size || separate && depth < -1;
                if ((sample || cropped) && TryGetViewportWorldAabb(target, out bounds) && cropped)
                    _zEye.CroppedBounds = bounds;

                CMUZSceneStamp? stamp = null;
                if (sample && bounds.Width > 0 && bounds.Height > 0)
                {
                    stamp = CaptureLowerScene(floor.Uid, floor.Id, bounds, mask!, adaptive);
                    // A busy floor still renders live. Back off from checking whether it
                    // can be cached, instead of walking the same crowd twice every frame.
                    if (!stamp.HasValue || !stamp.Value.Static && layer.Stamp != stamp)
                        layer.RetryAfter = _timing.FrameStartTime + TimeSpan.FromMilliseconds(200);
                }

                // A volatile background forces every nearer layer to draw. Avoid scanning
                // those nearer sprite trees or saving images we cannot reuse.
                canSave &= timed || stamp.HasValue;
                if (canReuse && stamp is { } current && layer.Stamp == current &&
                    (inTarget || layer.Background != null) &&
                    current.Fresh(depth, adaptive, cacheScenery, _timing.CurTick == layer.Tick,
                        _timing.FrameStartTime - layer.Updated))
                {
                    if (_zRenderDiagnostics)
                    {
                        LastZRenderDebugStats.ReusedLowerPasses++;
                        if (current.Static)
                            LastZRenderDebugStats.ReusedStaticPasses++;
                    }
                    restore = inTarget ? null : layer.Background;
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
                    var pixels = depth == -1 ? region.Pixels : crop.Pixels;
                    LastZRenderDebugStats.SecondaryPixels += pixels;
                    LastZRenderDebugStats.DeepCropPixelsSaved += region.Pixels - pixels;
                    LastZRenderDebugStats.LowerRenderMs += GetElapsedMilliseconds(start);
                    LastZRenderDebugStats.LowerRenderedDepths.Add(depth);
                }

                layer.Stamp = stamp;
                layer.Tick = _timing.CurTick;
                layer.Updated = _timing.FrameStartTime;
                if (inTarget || !stamp.HasValue)
                    continue;

                BlitLower(handle, target.RenderTarget.Texture, layer.GetBackground(_clyde, crop.Target), area, true);
            }

            if (!haveImage)
                continue;
            if (!direct)
                BlitLower(handle, (restore ?? foreground.RenderTarget).Texture, source.RenderTarget, destination, !drew);
            slice.View = view;
            drew = true;
        }
        return drew;
    }
}
