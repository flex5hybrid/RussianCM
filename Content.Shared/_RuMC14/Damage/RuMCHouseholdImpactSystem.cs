using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Wall;
using Robust.Shared.Prototypes;

namespace Content.Shared._RuMC14.Damage;

public sealed class RuMCHouseholdImpactSystem : EntitySystem
{
    private static readonly ProtoId<DamageContainerPrototype> StructuralInorganic = "StructuralInorganic";
    private static readonly ProtoId<DamageContainerPrototype> StructuralBiological = "StructuralBiological";

    public override void Initialize()
    {
        SubscribeLocalEvent<DamageableComponent, BeforeDamageChangedEvent>(OnBeforeDamage);
    }

    private void OnBeforeDamage(Entity<DamageableComponent> target, ref BeforeDamageChangedEvent args)
    {
        if (args.Cancelled ||
            args.Impact.Delivery is not (DamageImpactDelivery.Melee or DamageImpactDelivery.Thrown) ||
            !HasComp<RuMCHouseholdImpactComponent>(args.Source) ||
            args.Damage.GetTotal() <= FixedPoint2.Zero)
            return;

        if (HasComp<WallComponent>(target) ||
            TryComp<InjurableComponent>(target, out var injury) &&
            (injury.DamageContainer == StructuralInorganic || injury.DamageContainer == StructuralBiological))
            args.Cancelled = true;
    }
}
