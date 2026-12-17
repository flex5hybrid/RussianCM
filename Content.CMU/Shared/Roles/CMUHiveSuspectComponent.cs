using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Roles;

/// <summary>A manual command designation. It says nothing about actual hive membership.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUHiveSuspectComponent : Component;
