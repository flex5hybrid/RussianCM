using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Weapons.Safety;

/// <summary>
/// Guns handed out by this vendor, and guns inside cases it hands out, come with no magazine or rounds in them if
/// <see cref="Unload"/>, and with the safety on if <see cref="Safety"/>.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUVendGunsOnSafetyComponent : Component
{
    [DataField]
    public bool Unload = true;

    /// <summary>
    /// Safeties default to off; set this to have vended guns come with the safety on.
    /// </summary>
    [DataField]
    public bool Safety;
}
