using Content.Shared.NPC.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Callsigns;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AU14CallsignConsoleComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public string Faction = string.Empty;

    // a viewing terminal: shows the roster but refuses every edit, regardless
    // of the viewer's training (e.g. the directory carried on ANPRC packs)
    [DataField, AutoNetworkedField]
    public bool ReadOnly;

    // teams outside the marine factions (the Lasalle HIG) carry no marine faction to
    // match: members of this NPC faction may view the roster as well
    [DataField, AutoNetworkedField]
    public ProtoId<NpcFactionPrototype>? NpcFaction;
}
