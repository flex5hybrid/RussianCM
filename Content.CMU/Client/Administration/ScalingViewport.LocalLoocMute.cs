using Content.Client.CMU14.ZLevels.Core;
using Robust.Client.GameObjects;
using Robust.Shared.Map;

namespace Content.Client.Viewport;

public sealed partial class ScalingViewport
{
    internal bool IsPlayerOnScreen(EntityUid viewer, Entity<SpriteComponent> target)
    {
        if (_viewport == null || _eye == null || !VisibleInTree)
            return false;

        var coordinates = _transform.GetMapCoordinates(target);
        var position = coordinates.Position;
        var origin = _eye.Position;
        var sightTarget = coordinates;
        if (coordinates.MapId != origin.MapId)
        {
            if (!RenderZLevels || _zEye.BaseMapId != origin.MapId)
                return false;

            var bounds = _lookup.GetWorldAABB(target);
            if (_drawStairPreviewComposite && _stairPreviewEye.Position.MapId == coordinates.MapId)
            {
                if (_zRenderPlan.StairPreview.ClassifyBounds(bounds) == CMUZVisibility.Hidden)
                    return false;
                position -= _stairPreviewEye.VisualZOffset;
                origin = _stairPreviewEye.Position;
            }
            else if (_zEye.Depth == 1 && _zEye.Position.MapId == coordinates.MapId)
            {
                position -= _zEye.VisualZOffset;
                origin = _zEye.Position;
            }
            else
            {
                var visibleDepth = 0;
                for (var depth = -1; depth >= _zEye.LowestDepth; depth--)
                {
                    var mask = _zRenderPlan.FindLowerPass(depth, coordinates.MapId);
                    if (mask != null && mask.ClassifyBounds(bounds) != CMUZVisibility.Hidden)
                    {
                        visibleDepth = depth;
                        break;
                    }
                }
                if (visibleDepth == 0)
                    return false;
                position -= (-_eye.Rotation).ToWorldVec() * CMUClientZLevelsSystem.ZLevelOffset * visibleDepth;
                sightTarget = new MapCoordinates(position, origin.MapId);
            }
        }

        var drawArea = GlobalPixelRect.Intersection(GetDrawBox().Translated(GlobalPixelPosition));
        if (drawArea is not { } area)
            return false;

        var boundsOnMap = _entityManager.System<SpriteSystem>().CalculateBounds(target, position,
            _transform.GetWorldRotation(target), _eye.Rotation);
        var boundsInPixels = GetWorldToScreenMatrix().TransformBox(boundsOnMap);
        return boundsInPixels.Intersects(new Box2(area.TopLeft, area.BottomRight)) &&
               (!_eye.DrawFov || _examine.InRangeUnOccluded(origin, sightTarget,
                   0, (viewer, target.Owner), static (uid, pair) => uid == pair.viewer || uid == pair.Owner));
    }
}
