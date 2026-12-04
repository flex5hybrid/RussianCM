namespace Content.Shared._RMC14.Dropship.Weapon;

/// <summary>Surface loads and the dedicated breacher keep their roles on legacy weapon mounts.</summary>
public abstract partial class SharedDropshipWeaponSystem
{
    /// <summary>The munition's reach as the weapon will fire it.</summary>
    public static (int ZLevelPenetration, int BreachRadius, bool PenetratesRock) CMUEffectiveReach(
        DropshipWeaponComponent? weapon,
        DropshipAmmoComponent ammo)
    {
        return ammo.BreachRadius > 0 ? (1, 1, false) : (0, 0, false);
    }

}
