using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.Xenonids.Construction;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedXenoConstructionSystem))]
public sealed partial class XenoSecretionLimitedComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntProtoId<XenoSecretionLimitedComponent>? Id;

    [DataField, AutoNetworkedField]
    public int Amount = 1;

    /// <summary>
    /// When true, this structure can be built without an amount limit.
    /// The component is still kept for hijack cleanup and other structure tracking.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Unlimited;

    [DataField, AutoNetworkedField]
    public EntityUid? Xeno;
}
