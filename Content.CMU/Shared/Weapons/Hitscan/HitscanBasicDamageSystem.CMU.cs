using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Xenonids;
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

    // Apply the same fractional range loss to either profile. The ray keeps its normal
    // damage and penetration against humans, structures, larvae and higher castes.
    private DamageSpecifier CMUHitDamage(EntityUid hitscan, in HitscanRaycastFiredData data,
        DamageSpecifier baseDamage, out int armorPiercing)
    {
        armorPiercing = 0;
        var damage = CMUApplyFalloff(hitscan, data, baseDamage * _damage.UniversalHitscanDamageModifier);
        if (TryComp(hitscan, out CMUHitscanXenoDamageComponent? profile) &&
            TryComp(data.HitEntity, out XenoComponent? xeno) && xeno.Tier is 1 or 2 &&
            baseDamage.GetTotal() > 0)
        {
            armorPiercing = profile.ArmorPiercingAdjustment;
            return profile.Damage * (damage.GetTotal() / baseDamage.GetTotal());
        }

        return damage;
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
