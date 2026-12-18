using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Weapons.Taser;

/// <summary>
/// Taser prongs stuck in someone. They stay in after the wire is reeled in or snaps, hurt every few steps the way
/// shrapnel does, and stay until someone (the victim included) pulls them out with the "Remove taser prongs" verb.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(CMUTetherTaserSystem))]
public sealed partial class CMUTaserProngsComponent : Component
{
    /// <summary>How many probes are stuck in them. Each probe is a pair of prongs.</summary>
    [DataField, AutoNetworkedField]
    public int Count;

    /// <summary>The most probes counted at once; more hits don't add to the pain past this.</summary>
    [DataField]
    public int MaxCount = 4;

    /// <summary>Pain added each movement pulse, per probe stuck in them.</summary>
    [DataField]
    public float PainPerProbe = 1f;

    /// <summary>Pain added, per probe, when they're pulled out.</summary>
    [DataField]
    public float RemovePainPerProbe = 2f;

    /// <summary>Piercing damage, per probe, left on the torso as a small wound when they're pulled out.</summary>
    [DataField]
    public float RemoveDamagePerProbe = 1f;

    /// <summary>Tiles walked between pain pulses.</summary>
    [DataField]
    public float PainDistance = 0.75f;

    /// <summary>Pain pulses never come closer together than this.</summary>
    [DataField]
    public TimeSpan PainCooldown = TimeSpan.FromSeconds(1.25);

    /// <summary>How long pulling them out takes.</summary>
    [DataField]
    public TimeSpan RemoveDelay = TimeSpan.FromSeconds(2);

    /// <summary>The "you can feel the taser prongs in you" popup shows at most once this often.</summary>
    [DataField]
    public TimeSpan FeelCooldown = TimeSpan.FromSeconds(30);

    [DataField, AutoPausedField]
    public TimeSpan NextFeel;

    [DataField, AutoPausedField]
    public TimeSpan NextPain;

    [DataField]
    public float Walked;
}
