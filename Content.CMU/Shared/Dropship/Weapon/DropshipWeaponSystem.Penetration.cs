using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Dropship.Weapon;

/// <summary>
/// CAS penetration toggle, off by default. A weapon whose loaded munition can penetrate (z-level reach, breach
/// or rock) fires it with penetration switched off unless the crew switches it on: the shot then strikes the first level without an opening like any
/// plain munition, and reaches the target <see cref="CMUPenetrationOffTravelSaving"/> sooner.
/// </summary>
public abstract partial class SharedDropshipWeaponSystem
{
    public static readonly TimeSpan CMUPenetrationOffTravelSaving = TimeSpan.FromSeconds(2);

    private void OnWeaponsPenetrationMsg(Entity<DropshipTerminalWeaponsComponent> ent, ref CMUDropshipTerminalWeaponsPenetrationMsg args)
    {
        var screen = args.First ? ent.Comp.ScreenOne : ent.Comp.ScreenTwo;
        if (!TryGetEntity(screen.Weapon, out var weapon) ||
            !TryComp(weapon, out DropshipWeaponComponent? weaponComp) ||
            !_dropship.TryGetGridDropship(weapon.Value, out var dropship) ||
            !_dropship.TryGetGridDropship(ent.Owner, out var terminalDropship) ||
            dropship != terminalDropship)
        {
            return;
        }

        weaponComp.CMUPenetrationDisabled = args.Disabled;
        Dirty(weapon.Value, weaponComp);
        Dirty(ent);
    }

    /// <summary>Whether this munition has any penetration that could be switched off.</summary>
    public static bool CMUHasPenetration(DropshipAmmoComponent ammo)
        => ammo.ZLevelPenetration > 0 || ammo.BreachRadius > 0 || ammo.PenetratesRock;

    /// <summary>Whether this weapon fires this munition with its penetration switched off.</summary>
    public static bool CMUPenetrationOff(DropshipWeaponComponent? weapon, DropshipAmmoComponent ammo)
        => weapon is { CMUPenetrationDisabled: true } && CMUHasPenetration(ammo);

    /// <summary>The munition's reach as the weapon will fire it.</summary>
    public static (int ZLevelPenetration, int BreachRadius, bool PenetratesRock) CMUEffectiveReach(
        DropshipWeaponComponent? weapon,
        DropshipAmmoComponent ammo)
    {
        return CMUPenetrationOff(weapon, ammo)
            ? (0, 0, false)
            : (ammo.ZLevelPenetration, ammo.BreachRadius, ammo.PenetratesRock);
    }

    /// <summary>The munition's travel time as the weapon will fire it.</summary>
    public static TimeSpan CMUEffectiveTravelTime(DropshipWeaponComponent? weapon, DropshipAmmoComponent ammo, TimeSpan travelTime)
    {
        if (!CMUPenetrationOff(weapon, ammo))
            return travelTime;

        var faster = travelTime - CMUPenetrationOffTravelSaving;
        return faster < TimeSpan.Zero ? TimeSpan.Zero : faster;
    }
}

[Serializable, NetSerializable]
public sealed class CMUDropshipTerminalWeaponsPenetrationMsg(bool first, bool disabled) : BoundUserInterfaceMessage
{
    public readonly bool First = first;
    public readonly bool Disabled = disabled;
}
