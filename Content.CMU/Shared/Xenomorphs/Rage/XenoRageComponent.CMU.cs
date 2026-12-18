using Robust.Shared.GameStates;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._RMC14.Xenonids.Rage;

public sealed partial class XenoRageComponent
{
    [DataField, AutoNetworkedField]
    public TimeSpan RageGainInterval;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoNetworkedField, AutoPausedField]
    public TimeSpan NextRageGainAt;
}
