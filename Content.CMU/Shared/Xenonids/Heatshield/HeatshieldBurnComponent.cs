using Content.Shared._RMC14.Atmos;

namespace Content.Shared._RMC14.Xenonids.Heatshield;

/// <summary>
/// Tracks a mob whose fire came from a Heatshield fire source.
/// While dead, this fire deals no damage and is extinguished after <see cref="CorpseExpiresAt"/>.
/// </summary>
[RegisterComponent]
[Access(typeof(XenoHeatshieldSystem), typeof(SharedRMCFlammableSystem), Other = AccessPermissions.ReadWrite)]
public sealed partial class HeatshieldBurnComponent : Component
{
    /// <summary>
    /// How long the fire lingers on a corpse before it is extinguished.
    /// </summary>
    [DataField]
    public TimeSpan CorpseBurnDuration = TimeSpan.FromSeconds(2);

    /// <summary>
    /// When the corpse fire should be put out. Zero while the mob is alive.
    /// </summary>
    [DataField]
    public TimeSpan CorpseExpiresAt;
}
