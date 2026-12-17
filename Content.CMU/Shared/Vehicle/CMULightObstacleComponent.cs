using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Vehicle;

/// <summary>Contact does not damage heavy vehicle hulls or wheels.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMULightObstacleComponent : Component;
