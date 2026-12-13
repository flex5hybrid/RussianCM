using Content.Shared._RMC14.Armor;
using Content.Shared.CMU14.Particles;
using Content.Shared.CMU14.Weapons.Hitscan;
using Content.Shared.CMU14.Weapons.LaserBeam;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Weapons.Hitscan.Events;

namespace Content.Shared.Weapons.Hitscan.Systems;

// CMU14: hitscan shots can pierce armor (CMArmorPiercing on the shot) and lose damage with range
// (CMUHitscanDamageFalloff), like RMC projectiles.
public sealed partial class HitscanBasicDamageSystem
{
    [Dependency] private SharedTransformSystem _cmuTransform = default!;

    /// <summary>
    /// The shot, when the armor system reads its armor piercing or the hit particles need to know it was a laser or
    /// other energy shot; otherwise none.
    /// </summary>
    private EntityUid? CMUTool(EntityUid hitscan)
    {
        return HasComp<CMArmorPiercingComponent>(hitscan) ||
               HasComp<CMULaserBeamComponent>(hitscan) ||
               HasComp<CMUEnergyImpactComponent>(hitscan)
            ? hitscan
            : null;
    }

    private DamageSpecifier CMUApplyFalloff(EntityUid hitscan, in HitscanRaycastFiredData data, DamageSpecifier damage)
    {
        if (data.HitEntity is not { } target ||
            !TryComp(hitscan, out CMUHitscanDamageFalloffComponent? falloff) ||
            falloff.MinRemainingDamageMult < 0)
        {
            return damage;
        }

        var from = data.Shooter ?? data.Gun;
        if (!_cmuTransform.GetMoverCoordinates(from).TryDistance(EntityManager, _cmuTransform, _cmuTransform.GetMoverCoordinates(target), out var distance))
            return damage;

        var minDamage = damage.GetTotal() * falloff.MinRemainingDamageMult;
        foreach (var threshold in falloff.Thresholds)
        {
            var past = distance - threshold.Range;
            if (past <= 0)
                continue;

            var total = damage.GetTotal();
            if (total <= minDamage)
                break;

            var minMult = FixedPoint2.Min(minDamage / total, 1);
            damage *= FixedPoint2.Clamp((total - past * threshold.Falloff) / total, minMult, 1);
        }

        return damage;
    }
}
