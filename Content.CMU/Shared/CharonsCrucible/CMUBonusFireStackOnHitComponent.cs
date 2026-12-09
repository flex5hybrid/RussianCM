namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// Projectile or beam that builds up heat on what it hits (A-M36, CM13 /datum/component/bonus_fire_stack).
/// Each hit adds <see cref="Stacks"/>; once a target reaches <see cref="IgniteThreshold"/> it bursts into flames.
/// Stacks start draining after <see cref="DecayDelay"/> without a hit.
/// </summary>
[RegisterComponent]
public sealed partial class CMUBonusFireStackOnHitComponent : Component
{
    /// <summary>Chance (0 to 1) that a hit adds its stacks at all.</summary>
    [DataField]
    public float Chance = 1;

    [DataField]
    public float Stacks = 12;

    [DataField]
    public float IgniteThreshold = 120;

    [DataField]
    public int Intensity = 30;

    [DataField]
    public int Duration = 30;

    [DataField]
    public float DecayPerSecond = 4;

    [DataField]
    public TimeSpan DecayDelay = TimeSpan.FromSeconds(5);
}
