using Content.Shared._RMC14.Projectiles;
using Content.Shared.FixedPoint;

namespace Content.Shared.CMU14.Weapons.Hitscan;

/// <summary>
/// RMC damage falloff (<see cref="RMCProjectileDamageFalloffComponent"/>) for hitscan shots: damage drops by each
/// threshold's falloff for every tile past its range, measured from the shooter to the target.
/// </summary>
[RegisterComponent]
public sealed partial class CMUHitscanDamageFalloffComponent : Component
{
    [DataField]
    public List<DamageFalloffThreshold> Thresholds = new();

    [DataField]
    public FixedPoint2 MinRemainingDamageMult = 0.05f;
}
