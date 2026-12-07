using Content.Shared.Actions;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Cassette;

/// <summary>
///     Lets a cassette player move on to the next song on its tape by itself when the current one ends.
///     Wraps around to the first song after the last, the same way the "Next song" action does.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(CMUCassetteAutoplaySystem))]
public sealed partial class CMUCassetteAutoplayComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Enabled;

    [DataField]
    public EntProtoId ToggleActionId = "CMUActionCassetteAutoplay";

    [DataField, AutoNetworkedField]
    public EntityUid? ToggleAction;
}

public sealed partial class CMUCassetteAutoplayToggleActionEvent : InstantActionEvent;
