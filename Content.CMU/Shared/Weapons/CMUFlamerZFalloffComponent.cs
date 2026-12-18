namespace Content.Shared.CMU14.Weapons;

/// <summary>Flamer fire loses intensity per z-level fallen.</summary>
[RegisterComponent]
[Access(typeof(CMUFlamerZFalloffSystem))]
public sealed partial class CMUFlamerZFalloffComponent : Component
{
    [DataField]
    public float FalloffPerLevel = 0.45f;
}
