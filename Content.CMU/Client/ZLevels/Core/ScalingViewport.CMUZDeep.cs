using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    // Project each aperture once for both regions. Bounds include the support of all
    // intervening blur filters. Unknown masks and grace keep the full lower target.
    private int? PlanDeepRegions(int count, int lowest, Matrix3x2 projection, Vector2 offset, bool adaptive)
    {
        for (var i = 0; i < count; i++)
        {
            var slice = _lowerSlices[i];
            slice.Bottom = lowest;
            slice.DeepBounds = null;
            slice.DeepPasses = 0;
        }

        if (lowest >= -1 || _zRenderPlan.BaseOpenings.Bounds.Count == 0 ||
            !adaptive && count == 1 && (!_crop || _lowerSlices[0].Region.Pixels < 65536))
            return null;

        // Start at the bottom. Once an opening reaches this region, all intervening
        // maps must draw over it, including floors with a gap in the depth numbering.
        var geometry = new HashCode();
        for (var depth = lowest; depth < -1; depth++)
        {
            if (_zRenderPlan.MapAt(depth) is not { } map)
                continue;

            var mask = _zRenderPlan.FindLowerPass(depth, map.Id);
            if (mask == null || mask.Bounds.Count == 0)
            {
                for (var i = 0; i < count; i++)
                {
                    _lowerSlices[i].Bottom = lowest;
                    _lowerSlices[i].DeepBounds = null;
                }
                return null;
            }

            if (adaptive)
            {
                geometry.Add(depth);
                geometry.Add(map.Id);
                geometry.Add(map.Uid);
                AddLowerGrids(ref geometry, map.Id, mask.WorldBounds);
            }

            var shift = -offset * depth;
            for (var j = 0; j < mask.Bounds.Count; j++)
            {
                var bounds = mask.Bounds[j];
                if (adaptive)
                    geometry.Add(bounds);
                var rect = projection.TransformBox(bounds.Translated(shift));
                for (var i = 0; i < count; i++)
                {
                    var slice = _lowerSlices[i];
                    var region = slice.Region;
                    if (!new Box2(region.Origin, region.Origin + region.Extent).Intersects(rect))
                        continue;

                    if (!slice.DeepBounds.HasValue)
                        slice.Bottom = depth;
                    slice.DeepBounds = slice.DeepBounds?.Union(rect) ?? rect;
                }
            }

            for (var i = 0; i < count; i++)
            {
                if (_lowerSlices[i].DeepBounds.HasValue)
                    _lowerSlices[i].DeepPasses++;
            }
        }

        for (var i = 0; i < count; i++)
        {
            var slice = _lowerSlices[i];
            if (slice.DeepBounds is not { } bounds)
            {
                if (count > 1)
                    slice.Bottom = -1;
                continue;
            }

            var region = slice.Region;
            slice.DeepBounds = new Box2((bounds.BottomLeft - region.Origin) * region.Scale,
                (bounds.TopRight - region.Origin) * region.Scale);
        }
        return adaptive ? geometry.ToHashCode() : null;
    }

    private readonly record struct DeepFrame(LowerView Key, Vector2 Origin, Box2 Coverage,
        int Geometry, int Passes, TimeSpan Captured)
    {
        public bool TryReuse(DeepFrame next, out Vector2 displacement)
        {
            displacement = default;
            var age = next.Captured - Captured;
            if (!CMUZSceneStamp.WithinDeepInterval(age) ||
                Key != next.Key || Geometry != next.Geometry || Passes != next.Passes)
                return false;

            // Always measure from the original capture in target pixels. Panning can
            // reuse the image only if all sampled pixels still fit inside the old crop.
            var delta = next.Origin - Origin;
            if (delta == Vector2.Zero)
                return true;

            if (!new Box2(delta, delta + Key.DeepRegion.Target).Contains(next.Coverage.Enlarged(2f)))
                return false;

            displacement = delta;
            return true;
        }
    }

    private DeepFrame? CaptureDeepFrame(LowerSlice slice, LowerView view, Matrix3x2 projection, int? geometry)
    {
        if (geometry == null || slice.DeepBounds is not { } coverage)
            return null;

        var region = view.Region;
        var deep = view.DeepRegion;
        var key = view with
        {
            Region = region with { Origin = Vector2i.Zero },
            DeepRegion = deep with { Origin = Vector2i.Zero },
            Position = new MapCoordinates(Vector2.Zero, view.Position.MapId),
            Offset = Vector2.Zero,
        };
        var origin = (projection.Translation - region.Origin) * region.Scale - deep.Origin;
        return new DeepFrame(key, origin, coverage.Translated(-(Vector2) deep.Origin),
            geometry.Value, slice.DeepPasses, _timing.FrameStartTime);
    }
}
