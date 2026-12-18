using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Visor;

/// <summary>Remembers a wearer's HUD choices while the corresponding optics are inactive.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUHelmetHudPreferencesComponent : Component
{
    public override bool SendOnlyToOwner => true;

    [DataField, AutoNetworkedField]
    public bool SquadIffEnabled = true;

    [DataField, AutoNetworkedField]
    public bool GrenadeWarningsEnabled = true;

    [DataField, AutoNetworkedField]
    public bool MotionLinkEnabled = true;

    [DataField, AutoNetworkedField]
    public bool AmmoHudEnabled = true;

    [DataField, AutoNetworkedField]
    public bool GunshipCrewIffEnabled = true;
}
