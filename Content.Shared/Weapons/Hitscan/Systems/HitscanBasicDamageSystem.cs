using Content.Shared.Damage.Systems;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Hitscan.Events;

namespace Content.Shared.Weapons.Hitscan.Systems;

public sealed partial class HitscanBasicDamageSystem : EntitySystem
{
    [Dependency] private DamageableSystem _damage = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<HitscanBasicDamageComponent, HitscanRaycastFiredEvent>(OnHitscanHit);
    }

    private void OnHitscanHit(Entity<HitscanBasicDamageComponent> ent, ref HitscanRaycastFiredEvent args)
    {
        if (args.Data.HitEntity == null)
            return;

        // CMU14: range falloff, armor penetration and target-specific damage.
        // var dmg = ent.Comp.Damage * _damage.UniversalHitscanDamageModifier;
        // dmg = CMUApplyFalloff(ent, args.Data, dmg);
        // if(!_damage.TryChangeDamage(args.Data.HitEntity.Value, dmg, out var damageDealt, origin: args.Data.Gun, tool: CMUTool(ent)))
        var dmg = CMUHitDamage(ent, args.Data, ent.Comp.Damage, out var armorPiercing);
        if (!_damage.TryChangeDamage(args.Data.HitEntity.Value, dmg, out var damageDealt,
                origin: args.Data.Gun, tool: CMUTool(ent), armorPiercing: armorPiercing)) // CMU14 end
            return;

        args.CMUDamage += damageDealt.GetTotal(); // CMU14
        var damageEvent = new HitscanDamageDealtEvent
        {
            Target = args.Data.HitEntity.Value,
            DamageDealt = damageDealt,
        };

        RaiseLocalEvent(ent, ref damageEvent);
    }
}
