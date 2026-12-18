using Robust.Shared.GameStates;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>
///     On a mob wading through uncovered lava tiles. Carries the lava's slowdown; the server adds and removes it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CMUInLavaComponent : Component
{
    [DataField, AutoNetworkedField]
    public float SpeedModifier = 1f;

    /// <summary>The lava tile last ignited on; stepping onto a different one ignites again.</summary>
    [ViewVariables]
    public (EntityUid Grid, Vector2i Tile)? LastTile;

    [ViewVariables]
    public TimeSpan NextDamageAt;
}
