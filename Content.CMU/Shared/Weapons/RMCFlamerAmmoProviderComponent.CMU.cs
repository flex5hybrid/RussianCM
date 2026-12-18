using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Weapons.Ranged.Flamer;

public sealed partial class RMCFlamerAmmoProviderComponent
{
    /// <summary>Maximum reach of the single-tile stream for ordinary fuel. Zero uses the cone.</summary>
    [DataField, AutoNetworkedField]
    public int StreamRange;
}
