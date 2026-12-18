using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Areas;

/// <summary>
/// Leaves the tile this entity is anchored on blank on the tactical map.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUTacticalMapHiddenComponent : Component;
