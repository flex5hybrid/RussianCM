using System.Numerics;
using Content.Shared._RMC14.Entrenching;
using Content.Shared.Body.Components;
using Content.Shared._RMC14.Armor;
using Content.Shared.Inventory;
using Content.Shared.Doors.Components;
using Content.Shared.Materials;
using Content.Shared.Mobs.Components;
using Content.Shared.Wall;
using Robust.Shared.Serialization;

namespace Content.Shared.Projectiles;

[Serializable, NetSerializable]
public enum CMUImpactSurface : byte
{
    None,
    Dust,
    Stone,
    Metal,
    Wood,
    Glass,
    Snow,
    Water,
    Armor,
    Ricochet,
    Flesh,
}

// Piggyback on the existing predicted impact, including its shooter exclusion and PVS filter.
public sealed partial class ImpactEffectEvent
{
    public CMUImpactSurface Surface;
    public byte Heading;
}

public abstract partial class SharedProjectileSystem
{
    internal static CMUImpactSurface XenoSurface(string? id) => id switch
    {
        "RMCXenoCrusher" or "RMCXenoCrusherCharger" or "RMCXenoRavagerHedgehog" or
            "CMXenoWarriorBulwark" => CMUImpactSurface.Armor,
        _ => CMUImpactSurface.Flesh,
    };

    internal CMUImpactSurface CMUHitSurface(EntityUid target)
    {
        if (HasComp<Content.Shared._RMC14.Xenonids.XenoComponent>(target))
            return XenoSurface(Prototype(target)?.ID);

        if (HasComp<MobStateComponent>(target) || HasComp<BloodstreamComponent>(target))
        {
            if (HasComp<CMArmorComponent>(target) ||
                EntityManager.System<InventorySystem>().TryGetSlotEntity(target, "outerClothing", out var worn) &&
                HasComp<CMArmorComponent>(worn))
                return CMUImpactSurface.Armor;
            return CMUImpactSurface.Flesh;
        }
        if (HasComp<BarricadeSandbagComponent>(target))
            return CMUImpactSurface.Dust;

        if (!TryComp<MetaDataComponent>(target, out var meta))
            return CMUImpactSurface.None;

        var id = meta.EntityPrototype?.ID ?? string.Empty;
        if (CMUMaterial(id) is { } surface)
            return surface;

        if (TryComp<PhysicalCompositionComponent>(target, out var composition))
        {
            var largest = 0;
            CMUImpactSurface? dominant = null;
            foreach (var (material, amount) in composition.MaterialComposition)
            {
                if (amount <= largest || CMUMaterial(material.Id) is not { } kind)
                    continue;

                largest = amount;
                dominant = kind;
            }

            if (dominant != null)
                return dominant.Value;
        }

        if (HasComp<DoorComponent>(target) || HasComp<BarricadeComponent>(target))
            return CMUImpactSurface.Metal;

        return HasComp<WallComponent>(target) ? CMUImpactSurface.Stone : CMUImpactSurface.Dust;
    }

    // Many RMC structures have no material composition. Use the stable prototype, never the translated name.
    internal static CMUImpactSurface? CMUMaterial(string id)
    {
        bool Has(string s) => id.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("Invisible") || Has("Resin") || Has("Flesh"))
            return CMUImpactSurface.None;
        if (Has("Wood") || Has("Tree") && !Has("Street") || Has("Plank"))
            return CMUImpactSurface.Wood;
        if (Has("Window") || Has("Glass"))
            return CMUImpactSurface.Glass;
        if (Has("ShallowWater") || Has("DeepWater") || Has("River") || Has("BeachWater") || Has("DesertWater"))
            return CMUImpactSurface.Water;
        if (Has("Snow") || Has("WallIce"))
            return CMUImpactSurface.Snow;
        if (Has("Rock") || Has("Stone") || Has("Concrete") || Has("Brick") || Has("Cave") || Has("Mineral"))
            return CMUImpactSurface.Stone;
        if (Has("Sand") || Has("Hesco") || Has("Dirt") || Has("Soil"))
            return CMUImpactSurface.Dust;
        if (Has("Metal") || Has("Steel") || Has("Reinforced") || Has("Grille") || Has("Hull") ||
            Has("Girder") || Has("Vehicle") || Has("Turret") || Has("Airlock") || Has("Titanium"))
            return CMUImpactSurface.Metal;
        return null;
    }

    // Blood is emitted by the existing CMU particle system. Only add armor sparks here.
    private static CMUImpactSurface CMULivingImpact(CMUImpactSurface surface,
        Content.Shared.Damage.DamageSpecifier? damage)
    {
        if (surface != CMUImpactSurface.Armor)
            return surface;
        return damage != null && damage.DamageDict.TryGetValue("Piercing", out var piercing) && piercing > 0
            ? CMUImpactSurface.Armor
            : CMUImpactSurface.None;
    }

    internal static byte CMUHeading(Vector2 velocity) =>
        unchecked((byte) (int) MathF.Round(MathF.Atan2(velocity.Y, velocity.X) * (256f / MathF.Tau)));
}
