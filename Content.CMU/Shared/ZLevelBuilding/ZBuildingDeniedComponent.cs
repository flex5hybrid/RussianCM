using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.ZLevelBuilding;

/// <summary>A round's admin override. Cave generation settings and mapper opt-outs are independent.</summary>
[RegisterComponent, NetworkedComponent, UnsavedComponent]
public sealed partial class ZBuildingDeniedComponent : Component;
