using System.Numerics;
using Content.Shared._RMC14.Barricade;
using Content.Shared._RMC14.Random;
using Content.Shared._RMC14.Sentry;
using Content.Shared.BarricadeBlock;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Physics;
using Robust.Shared.Timing;

// ReSharper disable CheckNamespace
namespace Content.Shared.Weapons.Hitscan.Systems;

/// <summary>
/// CMU14: barricades stop hitscan rays the way they stop bullets. A ray only tests opaque fixtures, which barricades
/// aren't, so each barricade it crosses before its hit gets the bullet rolls: <see cref="DirectionalBulletBlockerComponent"/>
/// (from the front cone, at its block chance) and <see cref="BarricadeBlockComponent"/> (its block percentage, unless the
/// shooter is close behind it and shooting over it). The rolls are seeded by tick, shot and barricade so the shooter's
/// client predicts the same result.
/// </summary>
public sealed partial class HitscanBasicRaycastSystem
{
    [Dependency] private SharedSentryTargetingSystem _cmuSentryTargeting = default!;
    [Dependency] private IGameTiming _cmuTiming = default!;

    private const uint CMUBarricadeSalt = 0x51ED270B;

    private RayCastResults? CMUBarricadeIntercept(
        RayCastResults? result,
        MapCoordinates from,
        Vector2 direction,
        float maxDistance,
        EntityUid shooter,
        EntityUid gun)
    {
        var reach = result?.Distance ?? maxDistance;
        if (reach <= 0f || direction.LengthSquared() < 0.0001f)
            return result;

        var ray = new CollisionRay(from.Position, direction.Normalized(), (int) CollisionGroup.BulletImpassable);
        foreach (var hit in _physics.IntersectRay(from.MapId, ray, reach, shooter, false))
        {
            if (hit.Distance >= reach)
                break;

            if (CMUBarricadeBlocks(hit.HitEntity, direction, shooter, gun))
                return hit;
        }

        return result;
    }

    private bool CMUBarricadeBlocks(EntityUid barricade, Vector2 direction, EntityUid shooter, EntityUid gun)
    {
        var directional = CompOrNull<DirectionalBulletBlockerComponent>(barricade);
        var cover = CompOrNull<BarricadeBlockComponent>(barricade);
        if (directional == null && cover == null)
            return false;

        if (directional != null)
        {
            // south is a barricade's front; a shot from the side or behind passes
            var front = _transform.GetWorldRotation(barricade).RotateVec(new Vector2(0, -1));
            var dot = Vector2.Dot(-direction.Normalized(), front);
            var angle = MathF.Acos(Math.Clamp(dot, -1f, 1f)) * 180f / MathF.PI;
            if (angle > directional.FrontBlockAngle / 2f)
                return false;

            if (CMUBarricadeRoll(gun, barricade, 1) > directional.BlockChance)
                return false;
        }

        if (cover != null)
        {
            if (_cmuSentryTargeting.ClearsBarricade(shooter, barricade, cover))
                return false;

            if (CMUBarricadeRoll(gun, barricade, 2) * 100f >= cover.Blocking)
                return false;
        }

        return true;
    }

    private float CMUBarricadeRoll(EntityUid gun, EntityUid barricade, uint roll)
    {
        long seed = _cmuTiming.CurTick.Value;
        seed <<= 32;
        seed |= (uint) GetNetEntity(gun).Id * 0x9E3779B1u ^ (uint) GetNetEntity(barricade).Id ^ CMUBarricadeSalt * roll;
        return new Xoroshiro64S(seed).NextFloat();
    }
}
