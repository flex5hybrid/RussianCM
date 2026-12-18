using Content.Shared.NPC.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.Marines;

/// <summary>
///     Marine HUD icons that belong to the mob rather than its headset (the Lasalle staff seeing each other). Taking
///     off an icon-granting headset goes back to these instead of removing the icons.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUIntrinsicMarineIconsComponent : Component
{
    [DataField]
    public List<ProtoId<NpcFactionPrototype>>? Factions;

    [DataField]
    public bool BypassFactionIcons;
}
