using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Dropship;

/// <summary>
///     A ship's home pad that no dropship navigation console lists or flies to. A dropship only comes back here when
///     it is recalled from the ship itself (the LBV Vigilance overwatch console), so the crew it carried down cannot
///     fly themselves home.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUDropshipRecallOnlyDestinationComponent : Component;

/// <summary>
///     On a dropship navigation console: it lists and flies to only the destinations its WhitelistedShuttle faction
///     controls, not the planet's open landing zones. The Vigilance's Remedy flies only to its mission's pads.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUDropshipOwnDestinationsOnlyComponent : Component;
