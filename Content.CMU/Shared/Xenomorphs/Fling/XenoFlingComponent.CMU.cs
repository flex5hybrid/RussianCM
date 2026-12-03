using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Xenonids.Fling;

public sealed partial class XenoFlingComponent
{
    [DataField, AutoNetworkedField]
    public int EnragedHealThreshold = 2;
}
