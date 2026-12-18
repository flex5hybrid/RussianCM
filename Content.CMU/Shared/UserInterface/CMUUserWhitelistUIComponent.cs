using Content.Shared.Whitelist;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.UserInterface;

/// <summary>
///     Restricts this entity's user interfaces to users matching <see cref="Whitelist"/>: anyone else can't open them
///     or send them anything. Admin ghosts are let through.
/// </summary>
[RegisterComponent, NetworkedComponent]
[Access(typeof(CMUUserWhitelistUISystem))]
public sealed partial class CMUUserWhitelistUIComponent : Component
{
    [DataField(required: true)]
    public EntityWhitelist Whitelist = new();

    [DataField]
    public LocId DeniedPopup = "cmu-user-whitelist-ui-denied";
}
