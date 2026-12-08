using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Atmos;

/// <summary>
/// Stores the remaining lifetime of a tile fire the first time the Heatshield strain absorbs from it.
/// The baseline is used so absorbing the same fire at range still eventually yields the full Heat value.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class TileFireAbsorbBaselineComponent : Component
{
    public TimeSpan Baseline;
}
