using Content.Shared.StatusIcon;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Roles;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUMobMemberComponent : Component
{
    [DataField, AutoNetworkedField]
    public ProtoId<FactionIconPrototype> StatusIcon = "CMUMobGoonIcon";
}

[Serializable, NetSerializable]
public sealed record CMUAcceptMobInviteEvent(NetEntity Boss);
