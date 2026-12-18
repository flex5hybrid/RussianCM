using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Server.CMU14.Atmos;

/// <summary>A harmless, anchored reservation for one incoming fire.</summary>
[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class CMUFireSpreadWarningComponent : Component
{
    [DataField]
    public EntityUid Source;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan IgniteAt;
}
