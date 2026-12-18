using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
/// Keeps lava from setting the wearer alight. The lava's own heat damage still burns them, since it ignores
/// every resistance. Granted to the wearer by heat suits such as the HZP-12 through ClothingGrantComponents.
/// On a vehicle (the RT-01) it stops lava burning the wheels and hull.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMULavaProtectionComponent : Component;
