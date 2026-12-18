using Content.Shared.Damage;

namespace Content.Shared.CMU14.Weapons.Hitscan;

/// <summary>Optional damage profile for a ray hitting a T1 or T2 xeno.</summary>
[RegisterComponent]
public sealed partial class CMUHitscanXenoDamageComponent : Component
{
    [DataField(required: true)]
    public DamageSpecifier Damage = new();

    /// <summary>Added to the ray's normal armor penetration.</summary>
    [DataField]
    public int ArmorPiercingAdjustment;
}
