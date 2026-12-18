using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Lasalle;

/// <summary>
///     Marks a Lasalle Bionational Hazard Intervention Group operative, for things only the HIG may use
///     (the Remedy's flight computer, through a <see cref="UserInterface.CMUUserWhitelistUIComponent"/>).
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMULasalleHIGComponent : Component;
