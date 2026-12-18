using Content.Shared.Alert;
using Content.Shared.FixedPoint;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Root;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentPause]
public sealed partial class CMURootReserveComponent : Component
{
    [DataField] public FixedPoint2 Capacity = 600;
    [DataField] public FixedPoint2 Remaining = 600;
    [DataField] public FixedPoint2 RechargePerSecond = 10;
    [DataField] public TimeSpan RechargeDelay = TimeSpan.FromSeconds(10);
    [DataField] public TimeSpan LinkDuration = TimeSpan.FromSeconds(10);
    [DataField] public float LinkFraction = 0.5f;
    [DataField] public float RescueRange = 8;
    [DataField] public FixedPoint2 LinkCost = 50;
    [DataField] public ProtoId<AlertPrototype> Alert = "CMURootReserve";
    [DataField] public EntityUid? LinkedAlly;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan LinkEnds;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan RechargeAt;
}

/// <summary>Replicated outline on both ends. Only a protected ally has a damage source.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMURootProtectionComponent : Component
{
    [DataField] public EntityUid? Source;
}
