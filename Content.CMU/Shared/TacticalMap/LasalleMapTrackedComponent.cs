using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.TacticalMap;

/// <summary>
/// Puts this mob's blip on the private Lasalle Bionational tactical map (computers with faction LASALLE, e.g. the
/// LBV Vigilance's overwatch console and map tables) instead of a military faction's map.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class LasalleMapTrackedComponent : Component;
