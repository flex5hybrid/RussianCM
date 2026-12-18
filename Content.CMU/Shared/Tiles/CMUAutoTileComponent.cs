using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Tiles;

/// <summary>
///     Makes an anchored entity part of a <see cref="CMUAutoTileSetPrototype"/>: neighbours in the same set
///     (entities or tiles) connect to it, and unless <see cref="Morph"/> is off its sprite's first layer
///     switches state to fit them.
/// </summary>
[RegisterComponent]
public sealed partial class CMUAutoTileComponent : Component
{
    [DataField(required: true)]
    public ProtoId<CMUAutoTileSetPrototype> Set;

    /// <summary>False to connect to the set without changing this entity's own sprite (e.g. lava lattice).</summary>
    [DataField]
    public bool Morph = true;
}
