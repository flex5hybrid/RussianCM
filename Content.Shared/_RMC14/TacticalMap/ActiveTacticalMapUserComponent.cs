using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.TacticalMap;

[AutoGenerateComponentState(true)] // CMU14: send the private crew marker.
[RegisterComponent, NetworkedComponent]
[Access(typeof(SharedTacticalMapSystem))]
public sealed partial class ActiveTacticalMapUserComponent : Component;
