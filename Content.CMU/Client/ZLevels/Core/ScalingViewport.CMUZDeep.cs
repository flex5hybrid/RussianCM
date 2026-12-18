using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    // Two separated openings can lead to different depths. The pass masks already
    // include filter support. Compare in source pixels before applying the crop.
    private int RegionLowestDepth(EntityUid map, CMUZRenderRegion region, int lowest, Matrix3x2 projection,
        Vector2 offset)
    {
        if (_zRenderPlan.BaseOpenings.Bounds.Count == 0)
            return lowest;

        var pixels = new Box2(region.Origin, region.Origin + region.Extent);
        for (var depth = lowest; depth < -1; depth++)
        {
            if (!_zLevels.TryMapOffset(map, depth, out _, out var comp))
                continue;

            var mask = _zRenderPlan.FindLowerPass(depth, comp.MapId);
            if (mask == null || mask.Bounds.Count == 0)
                return depth;

            for (var i = 0; i < mask.Bounds.Count; i++)
            {
                if (pixels.Intersects(projection.TransformBox(mask.Bounds[i].Translated(-offset * depth))))
                    return depth;
            }
        }

        return -1;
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

            // Always measure from the original capture. A pan can reuse the image only
            // when all currently sampled pixels still fit inside the old padded crop.
            var delta = next.Origin - Origin;
            if (delta == Vector2.Zero)
                return true;

            if (!new Box2(delta, delta + Key.Region.Extent).Contains(next.Coverage.Enlarged(2f)))
                return false;

            displacement = delta * Key.Region.Scale;
            return true;
        }
    }

    private DeepFrame? CaptureDeepFrame(EntityUid map, LowerView view, Matrix3x2 projection, Vector2 offset)
    {
        if (_zRenderPlan.BaseOpenings.Bounds.Count == 0)
            return null;

        var geometry = new HashCode();
        var region = view.Region;
        var pixels = new Box2(region.Origin, region.Origin + region.Extent);
        Box2? coverage = null;
        var passes = 0;
        for (var depth = view.Lowest; depth < -1; depth++)
        {
            if (!_zLevels.TryMapOffset(map, depth, out var lower, out var comp))
                continue;

            var mask = _zRenderPlan.FindLowerPass(depth, comp.MapId);
            if (mask == null || mask.Bounds.Count == 0)
                return null;

            passes++;
            geometry.Add(depth);
            geometry.Add(comp.MapId);
            geometry.Add(lower.Value.Owner);
            AddLowerGrids(ref geometry, comp.MapId, mask.WorldBounds);
            for (var i = 0; i < mask.Bounds.Count; i++)
            {
                var bounds = mask.Bounds[i];
                geometry.Add(bounds);
                var rect = projection.TransformBox(bounds.Translated(-offset * depth));
                if (pixels.Intersects(rect))
                    coverage = coverage?.Union(rect) ?? rect;
            }
        }

        if (coverage == null)
            return null;

        // The view matrix accounts for position and eye offset. All non-translation
        // inputs, including map, zoom, lighting, tile revision and target size, must match.
        var key = view with
        {
            Region = region with { Origin = Vector2i.Zero },
            Position = new MapCoordinates(Vector2.Zero, view.Position.MapId),
            Offset = Vector2.Zero,
        };
        return new DeepFrame(key, projection.Translation - region.Origin,
            coverage.Value.Translated(-(Vector2) region.Origin), geometry.ToHashCode(), passes, _timing.FrameStartTime);
    }
}
