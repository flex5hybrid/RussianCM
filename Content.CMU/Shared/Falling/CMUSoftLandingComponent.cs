using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Falling;

/// <summary>Suppresses landing injury and impact when dropping between floors.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUSoftLandingComponent : Component;
