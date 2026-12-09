using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Capture;

[RegisterComponent, NetworkedComponent, Access(typeof(CMUNeoCaptureSystem))]
public sealed partial class CMUNeoCaptureComponent : Component
{
    [DataField(required: true)]
    public float StruggleSpeed;

    [DataField(required: true)]
    public TimeSpan StruggleDuration;
}

/// <summary>The victim owns the struggle so a handoff preserves progress.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(CMUNeoCaptureSystem))]
public sealed partial class CMUCaptureStruggleComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Holder;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan? EndsAt;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan? ResetAt;

    // Fraction still to struggle when another caste takes over, measured at release.
    [DataField]
    public double Remaining = 1;
}
