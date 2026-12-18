using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Xenonids.Construction;

/// <summary>
/// Prevents other structures with this component from being built within <see cref="Radius"/> tiles of this one.
/// Other structures, such as walls, do not block placement unless they are on the target tile itself.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class XenoConstructionSpacingComponent : Component
{
    /// <summary>
    /// Chebyshev distance in tiles. A radius of 1 means one structure per 3x3 area.
    /// </summary>
    [DataField]
    public int Radius = 1;
}
