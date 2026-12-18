using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Callsigns;

/// <summary>
///     Lets the holder edit callsign terminals for these factions without the usual radio training and marine faction
///     (the Lasalle HIG leads on the HIG callsign terminal). Networked so the terminal shows them its edit controls.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class CMUCallsignEditorComponent : Component
{
    [DataField, AutoNetworkedField]
    public HashSet<string> Factions = new();
}
