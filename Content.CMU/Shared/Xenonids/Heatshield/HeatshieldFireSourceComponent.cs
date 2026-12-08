using Content.Shared._RMC14.Atmos;

namespace Content.Shared._RMC14.Xenonids.Heatshield;

/// <summary>
/// Marks a tile fire spawned by the Heatshield defender's Fuel Jump or Fire Sweep.
/// These fires deliberately do not ignite or burn corpses; fire they leave on a mob that later dies
/// is put out after <see cref="CorpseBurnDuration"/>.
/// </summary>
[RegisterComponent]
[Access(typeof(XenoHeatshieldSystem), typeof(SharedRMCFlammableSystem))]
public sealed partial class HeatshieldFireSourceComponent : Component
{
    /// <summary>
    /// How long a fire from this source lingers on a corpse before it is extinguished.
    /// </summary>
    [DataField]
    public TimeSpan CorpseBurnDuration = TimeSpan.FromSeconds(2);
}
