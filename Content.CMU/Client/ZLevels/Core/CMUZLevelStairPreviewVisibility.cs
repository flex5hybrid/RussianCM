using System.Numerics;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.ZLevels.Core;

internal static class CMUZLevelStairPreviewVisibility
{
    private const float DirectionEpsilon = 0.001f;
    private const float StairFootprintHalfExtent = 0.5f + DirectionEpsilon;

    /// <summary>
    /// Clip the tile search to the forward half-plane, retaining its enclosing AABB. The existing
    /// corner and occlusion tests still decide visibility. A viewer on the step can see both sides.
    /// </summary>
    internal static bool TrySearchBounds(Vector2 viewer, Vector2 stair, Vector2 offset, Box2 view,
        out Box2 search)
    {
        search = view;
        if (ViewerInsideStairFootprint(viewer, stair))
            return true;

        var forward = stair - viewer;
        var far = new Vector2(forward.X > 0 ? view.Right : view.Left, forward.Y > 0 ? view.Top : view.Bottom);
        var distance = Vector2.Dot(forward, far - offset - stair) + DirectionEpsilon;
        if (distance < 0)
            return false;

        var min = view.BottomLeft;
        var max = view.TopRight;
        if (forward.X > 0)
            min.X = Math.Max(min.X, far.X - distance / forward.X - 0.02f);
        else if (forward.X < 0)
            max.X = Math.Min(max.X, far.X - distance / forward.X + 0.02f);
        if (forward.Y > 0)
            min.Y = Math.Max(min.Y, far.Y - distance / forward.Y - 0.02f);
        else if (forward.Y < 0)
            max.Y = Math.Min(max.Y, far.Y - distance / forward.Y + 0.02f);

        search = new Box2(min, max);
        return true;
    }

    public static bool IsInFrontOfStair(Vector2 viewerPosition, Vector2 stairPosition, Vector2 targetPosition)
    {
        var stairForward = stairPosition - viewerPosition;
        if (ViewerInsideStairFootprint(viewerPosition, stairPosition))
            return true;

        var stairToTarget = targetPosition - stairPosition;
        return Vector2.Dot(stairForward, stairToTarget) >= -DirectionEpsilon;
    }

    public static bool ProjectedBoundsStayInFrontOfStair(
        Vector2 viewerPosition,
        Vector2 stairPosition,
        Box2 bounds,
        Vector2 renderOffset)
    {
        return ProjectedCornersStayInFrontOfStair(viewerPosition, stairPosition,
            bounds.BottomLeft, bounds.TopLeft, bounds.TopRight, bounds.BottomRight, renderOffset);
    }

    public static bool ProjectedCornersStayInFrontOfStair(
        Vector2 viewerPosition,
        Vector2 stairPosition,
        Vector2 bottomLeft,
        Vector2 topLeft,
        Vector2 topRight,
        Vector2 bottomRight,
        Vector2 renderOffset)
    {
        return IsInFrontOfStair(viewerPosition, stairPosition, bottomLeft - renderOffset) &&
               IsInFrontOfStair(viewerPosition, stairPosition, topLeft - renderOffset) &&
               IsInFrontOfStair(viewerPosition, stairPosition, topRight - renderOffset) &&
               IsInFrontOfStair(viewerPosition, stairPosition, bottomRight - renderOffset);
    }

    private static bool ViewerInsideStairFootprint(Vector2 viewerPosition, Vector2 stairPosition)
    {
        var delta = viewerPosition - stairPosition;
        return MathF.Abs(delta.X) <= StairFootprintHalfExtent &&
               MathF.Abs(delta.Y) <= StairFootprintHalfExtent;
    }
}
