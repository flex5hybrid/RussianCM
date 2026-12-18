using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// Lets the wearer wade through lava: no burn, no entry feedback and no chance of getting stuck.
/// Granted to the wearer by heat suits such as the HZP-12 through ClothingGrantComponents.
/// Lava DamageOverTime prototypes give it a zero damage multiplier. On a vehicle (the RT-01) it stops lava burning
/// the hull.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMULavaProtectionComponent : Component;
