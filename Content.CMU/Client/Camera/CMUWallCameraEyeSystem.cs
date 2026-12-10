using System.Numerics;
using Content.Shared.CMU14.Camera;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Client.CMU14.Camera;

/// <summary>
/// Runs after the engine puts each eye on its entity, and moves a wall camera's eye out of the wall it hangs on so
/// the camera console can see the room in front of it.
/// </summary>
public sealed partial class CMUWallCameraEyeSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private EntityQuery<OccluderComponent> _occluderQuery;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesAfter.Add(typeof(EyeSystem));
        _occluderQuery = GetEntityQuery<OccluderComponent>();
    }

    public override void FrameUpdate(float frameTime)
    {
        var query = EntityQueryEnumerator<CMUWallCameraEyeComponent, EyeComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var camera, out var eyeComp, out var xform))
        {
            if (eyeComp.Eye is not { } eye || eyeComp.Target != null)
                continue;

            if (xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
                continue;

            var (worldPos, worldRot) = _transform.GetWorldPositionRotation(xform);
            var gridRot = _transform.GetWorldRotation(gridUid);
            var local = Vector2.Transform(worldPos, _transform.GetInvWorldMatrix(gridUid));
            var tile = _map.LocalToTile(gridUid, grid, new EntityCoordinates(gridUid, local));
            if (!TileOccluded(gridUid, grid, tile))
                continue;

            // Snap the facing to the grid so the eye leaves through the tile's edge, not its corner.
            var facing = (worldRot - gridRot).RotateVec(camera.Facing);
            var step = MathF.Abs(facing.X) > MathF.Abs(facing.Y)
                ? new Vector2(MathF.Sign(facing.X), 0)
                : new Vector2(0, MathF.Sign(facing.Y));

            var size = grid.TileSize;
            var min = new Vector2(tile.X, tile.Y) * size;
            var max = min + new Vector2(size, size);
            var outPos = local;
            if (step.X > 0)
                outPos.X = max.X + camera.Clearance;
            else if (step.X < 0)
                outPos.X = min.X - camera.Clearance;
            else if (step.Y > 0)
                outPos.Y = max.Y + camera.Clearance;
            else
                outPos.Y = min.Y - camera.Clearance;

            var world = Vector2.Transform(outPos, _transform.GetWorldMatrix(gridUid));
            eye.Position = new MapCoordinates(world, eye.Position.MapId);
        }
    }

    private bool TileOccluded(EntityUid gridUid, MapGridComponent grid, Vector2i tile)
    {
        var anchored = _map.GetAnchoredEntitiesEnumerator(gridUid, grid, tile);
        while (anchored.MoveNext(out var ent))
        {
            if (_occluderQuery.TryComp(ent, out var occluder) && occluder.Enabled)
                return true;
        }

        return false;
    }
}
