using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// Heat built up on a target by <see cref="CMUBonusFireStackOnHitComponent"/> projectiles.
/// Removed once the stacks drain to zero or the target ignites.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
public sealed partial class CMUBonusFireStackComponent : Component
{
    [DataField, AutoNetworkedField]
    public float Stacks;

    [DataField, AutoNetworkedField]
    public float IgniteThreshold = 120;

    [DataField]
    public int Intensity = 30;

    [DataField]
    public int Duration = 30;

    [DataField]
    public float DecayPerSecond = 4;

    [DataField]
    public TimeSpan DecayDelay = TimeSpan.FromSeconds(5);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan LastStack;
}
