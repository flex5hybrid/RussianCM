using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Placement;

/// <summary>
/// Lets an anchored entity sit anywhere inside its tile instead of at the tile centre, like CM13's pixel offsets.
/// Anchoring always snaps to the centre, so the offset is kept here and put back after every snap.
/// It is taken from where a mapper or admin places the entity, and saved with the map.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class CMUFreePlacementComponent : Component
{
    /// <summary>Offset from the tile centre, in tiles. Each axis stays within half a tile.</summary>
    [DataField, AutoNetworkedField]
    public Vector2 Offset;
}
