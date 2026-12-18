using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Access;

/// <summary>
///     Tracks whether a worn ID card's on-mob sprite has been hidden by its wearer.
///     The card stays in the ID slot and keeps working; it just isn't drawn on them.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
[Access(typeof(CMUIdCardVisibilitySystem))]
public sealed partial class CMUIdCardSpriteHiddenComponent : Component
{
    [DataField, AutoNetworkedField]
    public bool Hidden;
}
