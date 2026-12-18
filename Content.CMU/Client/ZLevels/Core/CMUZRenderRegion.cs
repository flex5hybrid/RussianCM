using System.Numerics;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.ZLevels.Core;

/// <summary>
/// A pixel-aligned source rectangle shared across depths. Keeping each stack together
/// preserves the order of overlapping translucent floors and only needs one final copy.
/// </summary>
internal readonly record struct CMUZRenderRegion(Vector2i Origin, Vector2i Extent, Vector2i Target)
{
    public Vector2 Scale => (Vector2) Target / (Vector2) Extent;
    public Vector2 Center => (Vector2) Origin + Extent / 2f;
    public long Pixels => (long) Target.X * Target.Y;

    public Vector2 CameraShift(IEye eye, Vector2 renderScale, Vector2i fullSize)
    {
        if (Extent == fullSize)
            return Vector2.Zero;

        eye.GetViewMatrixInv(out var inverse, renderScale);
        var delta = (Center - fullSize / 2f) * new Vector2(1, -1) / EyeManager.PixelsPerMeter;
        return Vector2.TransformNormal(delta, inverse);
    }

    public static CMUZRenderRegion Full(Vector2i size, float scale)
        => new(Vector2i.Zero, size, TargetSize(size, scale));

    public static CMUZRenderRegion Fit(Vector2i size, float scale, Matrix3x2 worldToLocal,
        IReadOnlyList<Box2> openings, int padding, Vector2i previousExtent)
    {
        if (openings.Count == 0)
            return Full(size, scale);

        var bounds = worldToLocal.TransformBox(openings[0]);
        for (var i = 1; i < openings.Count; i++)
            bounds = bounds.Union(worldToLocal.TransformBox(openings[i]));

        return FitBounds(size, scale, bounds, padding, previousExtent);
    }

    // At most one split. Only pay for a second world traversal when a wide empty strip
    // separates two sets of openings and the rounded, padded targets are still much cheaper.
    public static bool TrySplit(Vector2i size, float scale, Matrix3x2 worldToLocal, IReadOnlyList<Box2> openings,
        int padding, CMUZRenderRegion single, out CMUZRenderRegion first, out CMUZRenderRegion second,
        List<Box2>? projected = null)
    {
        first = single;
        second = default;
        if (openings.Count is < 2 or > 64 || single.Pixels < 131072)
            return false;

        // The stock launcher rejects localloc. Reuse the viewport's managed buffer each frame.
        projected ??= new List<Box2>(openings.Count);
        projected.Clear();
        for (var i = 0; i < openings.Count; i++)
            projected.Add(worldToLocal.TransformBox(openings[i]));

        var best = single.Pixels / 2;
        for (var axis = 0; axis < 2; axis++)
        {
            if (axis == 0)
                projected.Sort(static (a, b) => a.Left.CompareTo(b.Left));
            else
                projected.Sort(static (a, b) => a.Bottom.CompareTo(b.Bottom));

            var group = projected[0];
            var gap = 2f * padding;
            var split = 0;
            var before = default(Box2);
            for (var i = 1; i < projected.Count; i++)
            {
                var distance = axis == 0 ? projected[i].Left - group.Right : projected[i].Bottom - group.Top;
                if (distance > gap)
                {
                    gap = distance;
                    split = i;
                    before = group;
                }
                group = group.Union(projected[i]);
            }

            if (split == 0)
                continue;
            var after = projected[split];
            for (var i = split + 1; i < projected.Count; i++)
                after = after.Union(projected[i]);

            var a = FitBounds(size, scale, before, padding, default);
            var b = FitBounds(size, scale, after, padding, default);
            var end = a.Origin + a.Extent;
            if ((axis == 0 ? end.X > b.Origin.X : end.Y > b.Origin.Y) || a.Pixels + b.Pixels >= best)
                continue;
            first = a;
            second = b;
            best = a.Pixels + b.Pixels;
        }

        return second.Pixels > 0;
    }

    // Fit in the first floor's already-scaled pixels so the copy is exactly 1:1.
    // Require a large saving to pay for a second viewport and one extra composite.
    internal static CMUZRenderRegion FitDeep(Vector2i size, Box2 coverage, Vector2i previousExtent)
    {
        var full = Full(size, 1f);
        if (full.Pixels < 65536)
            return full;

        var crop = FitBounds(size, 1f, coverage, 32, previousExtent);
        return crop.Pixels * 2 <= full.Pixels ? crop : full;
    }

    private static CMUZRenderRegion FitBounds(Vector2i size, float scale, Box2 bounds, int padding, Vector2i previousExtent)
    {
        var min = Vector2.Max(Vector2.Zero, bounds.BottomLeft - new Vector2(padding));
        var max = Vector2.Min(size, bounds.TopRight + new Vector2(padding));
        if (!(max.X > min.X && max.Y > min.Y))
            return Full(size, scale);

        var x = Axis(size.X, min.X, max.X, previousExtent.X);
        var y = Axis(size.Y, min.Y, max.Y, previousExtent.Y);
        var extent = new Vector2i(x.Length, y.Length);
        // A near-full crop barely saves work and can add an otherwise unnecessary copy.
        if ((long) extent.X * extent.Y >= (long) size.X * size.Y * 0.8f)
            return Full(size, scale);

        return new CMUZRenderRegion(new Vector2i(x.Start, y.Start), extent, TargetSize(extent, scale));
    }

    private static (int Start, int Length) Axis(int full, float min, float max, int previous)
    {
        // Pan a fixed-size target with the camera. Only resize when a bucket is exceeded
        // or a whole bucket can be freed with room to spare.
        const int bucket = 128;
        var first = (int) MathF.Floor(min);
        var length = (int) MathF.Ceiling(max) - first;
        var rounded = Math.Min(full, (length + bucket - 1) / bucket * bucket);
        if (previous < full && previous >= rounded && previous - length < bucket + bucket / 2)
            rounded = previous;

        var start = Math.Clamp(first - (rounded - length) / 2, 0, full - rounded);
        return (start, rounded);
    }

    private static Vector2i TargetSize(Vector2i extent, float scale)
    {
        scale = float.IsFinite(scale) ? Math.Clamp(scale, 0.5f, 1f) : 1f;
        return new Vector2i((int) MathF.Ceiling(extent.X * scale), (int) MathF.Ceiling(extent.Y * scale));
    }

    public UIBox2 Destination(UIBox2 full, Vector2i size)
    {
        var ratio = full.Size / (Vector2) size;
        return UIBox2.FromDimensions(full.TopLeft + Origin * ratio, Extent * ratio);
    }
}
