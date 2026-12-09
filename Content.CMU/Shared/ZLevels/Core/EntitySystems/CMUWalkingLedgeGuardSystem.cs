// SPDX-License-Identifier: AGPL-3.0-only
using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared.Climbing.Components;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Shared.CMU14.ZLevels.Core.EntitySystems;

/// <summary>
/// Stops walking mobs from stepping off tiles with no standable ground, and keeps them immovable to
/// mob pushes while they are standing at such an edge.
/// </summary>
public sealed class CMUWalkingLedgeGuardSystem : EntitySystem
{
    // Matches the base xeno mob fixture radius. Keeping the body inside the tile is what makes the
    // clamp feel like a wall instead of letting the sprite hang over the hole.
    private const float BodyRadius = 0.35f;
    private const float MinVelocitySquared = 0.000001f;

    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUWalkingLedgeGuardComponent, CMUWalkingLedgeGuardEvent>(OnLedgeGuard);
        SubscribeLocalEvent<CMUWalkingLedgeGuardComponent, AttemptMobCollideEvent>(OnAttemptMobCollide);
    }

    private void OnLedgeGuard(Entity<CMUWalkingLedgeGuardComponent> ent, ref CMUWalkingLedgeGuardEvent args)
    {
        if (args.FrameTime <= 0f ||
            args.Velocity.LengthSquared() < MinVelocitySquared ||
            !TryComp<InputMoverComponent>(ent, out var mover) ||
            mover.Sprinting ||
            (TryComp<ClimbingComponent>(ent, out var climbing) && climbing.IsClimbing) ||
            !TryComp<CMUZPhysicsComponent>(ent, out var zPhys) ||
            !TryComp<PhysicsComponent>(ent, out var physics) ||
            physics.BodyStatus != BodyStatus.OnGround)
        {
            return;
        }

        var xform = Transform(ent);
        if (!TryGetLedgeGrid(xform, out var gridUid, out var grid))
            return;

        var worldPosition = _transform.GetWorldPosition(xform);
        var target = (ent.Owner, zPhys);
        if (!_zLevels.IsStandableAtWorldPosition(target, worldPosition))
            return;

        var tileSize = grid.TileSize;
        var localPosition = _map.WorldToLocal(gridUid, grid, worldPosition);
        var nextWorldPosition = worldPosition + args.Velocity * args.FrameTime;
        var nextLocalPosition = _map.WorldToLocal(gridUid, grid, nextWorldPosition);

        var currentTile = new Vector2i(
            (int)MathF.Floor(localPosition.X / tileSize),
            (int)MathF.Floor(localPosition.Y / tileSize));
        var delta = nextLocalPosition - localPosition;
        var clampedLocal = nextLocalPosition;

        var minX = currentTile.X * tileSize + BodyRadius;
        var maxX = (currentTile.X + 1) * tileSize - BodyRadius;
        var minY = currentTile.Y * tileSize + BodyRadius;
        var maxY = (currentTile.Y + 1) * tileSize - BodyRadius;

        var clampX = false;
        var clampY = false;
        var movingRight = delta.X > 0f;
        var movingLeft = delta.X < 0f;
        var movingUp = delta.Y > 0f;
        var movingDown = delta.Y < 0f;

        // Stop within one body radius of the edge, not just when the tile index changes, so the
        // resulting motion feels like hitting a wall instead of allowing the sprite to overhang.
        if (movingRight && nextLocalPosition.X > maxX &&
            !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(1, 0)))
        {
            clampX = true;
        }
        else if (movingLeft && nextLocalPosition.X < minX &&
                 !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(-1, 0)))
        {
            clampX = true;
        }

        if (movingUp && nextLocalPosition.Y > maxY &&
            !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(0, 1)))
        {
            clampY = true;
        }
        else if (movingDown && nextLocalPosition.Y < minY &&
                 !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(0, -1)))
        {
            clampY = true;
        }

        // The two cardinal neighbours can both be safe while the diagonal corner is not. In that
        // case clamp both axes so movement stops at the corner.
        if (!clampX && !clampY &&
            (movingRight || movingLeft) &&
            (movingUp || movingDown) &&
            ((movingRight && nextLocalPosition.X > maxX) || (movingLeft && nextLocalPosition.X < minX)) &&
            ((movingUp && nextLocalPosition.Y > maxY) || (movingDown && nextLocalPosition.Y < minY)))
        {
            var diagonalX = currentTile.X + (movingRight ? 1 : -1);
            var diagonalY = currentTile.Y + (movingUp ? 1 : -1);
            if (!IsTileStandable(target, gridUid, grid, new Vector2i(diagonalX, diagonalY)))
            {
                clampX = true;
                clampY = true;
            }
        }

        // Clamp only the blocked axes, so diagonal movement slides along the edge.
        if (clampX)
        {
            clampedLocal.X = movingRight
                ? MathF.Min(nextLocalPosition.X, MathF.Max(localPosition.X, maxX))
                : MathF.Max(nextLocalPosition.X, MathF.Min(localPosition.X, minX));
        }

        if (clampY)
        {
            clampedLocal.Y = movingUp
                ? MathF.Min(nextLocalPosition.Y, MathF.Max(localPosition.Y, maxY))
                : MathF.Max(nextLocalPosition.Y, MathF.Min(localPosition.Y, minY));
        }

        if (!clampX && !clampY)
            return;

        var clampedWorld = _map.LocalToWorld(gridUid, grid, clampedLocal);
        args.Velocity = (clampedWorld - worldPosition) / args.FrameTime;
    }

    private void OnAttemptMobCollide(Entity<CMUWalkingLedgeGuardComponent> ent, ref AttemptMobCollideEvent args)
    {
        if (!TryComp<InputMoverComponent>(ent, out var mover) ||
            mover.Sprinting ||
            (TryComp<ClimbingComponent>(ent, out var climbing) && climbing.IsClimbing) ||
            !TryComp<CMUZPhysicsComponent>(ent, out var zPhys) ||
            !TryComp<PhysicsComponent>(ent, out var physics) ||
            physics.BodyStatus != BodyStatus.OnGround)
        {
            return;
        }

        var xform = Transform(ent);
        if (!TryGetLedgeGrid(xform, out var gridUid, out var grid))
            return;

        var worldPosition = _transform.GetWorldPosition(xform);
        var target = (ent.Owner, zPhys);
        if (!_zLevels.IsStandableAtWorldPosition(target, worldPosition))
            return;

        var tileSize = grid.TileSize;
        var localPosition = _map.WorldToLocal(gridUid, grid, worldPosition);
        var currentTile = new Vector2i(
            (int)MathF.Floor(localPosition.X / tileSize),
            (int)MathF.Floor(localPosition.Y / tileSize));

        var nearLeft = localPosition.X <= currentTile.X * tileSize + BodyRadius;
        var nearRight = localPosition.X >= (currentTile.X + 1) * tileSize - BodyRadius;
        var nearBottom = localPosition.Y <= currentTile.Y * tileSize + BodyRadius;
        var nearTop = localPosition.Y >= (currentTile.Y + 1) * tileSize - BodyRadius;

        if (!nearLeft && !nearRight && !nearBottom && !nearTop)
            return;

        if ((nearLeft && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(-1, 0))) ||
            (nearRight && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(1, 0))) ||
            (nearBottom && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(0, -1))) ||
            (nearTop && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(0, 1))) ||
            (nearLeft && nearBottom && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(-1, -1))) ||
            (nearLeft && nearTop && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(-1, 1))) ||
            (nearRight && nearBottom && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(1, -1))) ||
            (nearRight && nearTop && !IsTileStandable(target, gridUid, grid, currentTile + new Vector2i(1, 1))))
        {
            args.Cancelled = true;
        }
    }

    private bool IsTileStandable(
        Entity<CMUZPhysicsComponent?> target,
        EntityUid gridUid,
        MapGridComponent grid,
        Vector2i tile)
    {
        var world = _map.LocalToWorld(gridUid, grid,
            new Vector2((tile.X + 0.5f) * grid.TileSize, (tile.Y + 0.5f) * grid.TileSize));
        return _zLevels.IsStandableAtWorldPosition(target, world);
    }

    private bool TryGetLedgeGrid(
        TransformComponent xform,
        out EntityUid gridUid,
        [NotNullWhen(true)] out MapGridComponent? grid)
    {
        gridUid = default;
        grid = null;
        if (xform.MapUid is not { } mapUid ||
            !HasComp<CMUZLevelMapComponent>(mapUid) ||
            xform.GridUid is not { } gridId ||
            !TryComp(gridId, out grid))
        {
            return false;
        }

        gridUid = gridId;
        return true;
    }
}
