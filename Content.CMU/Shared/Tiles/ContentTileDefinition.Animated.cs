using Content.Shared.CMU14.Tiles;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

// ReSharper disable once CheckNamespace
namespace Content.Shared.Maps;

public sealed partial class ContentTileDefinition
{
    /// <summary>
    ///     CMU14: an RSI state the client draws animated over every tile of this type, on the floor layer
    ///     (under decals and entities). Tiles can't animate on their own; <see cref="Sprite"/> is still the
    ///     static fallback used by the tile picker and anything else that reads the tile texture.
    /// </summary>
    [DataField("cmuAnimatedSprite")]
    public SpriteSpecifier? CMUAnimatedSprite;

    /// <summary>
    ///     CMU14: this tile morphs to fit its neighbours using this set's states (drawn animated like
    ///     <see cref="CMUAnimatedSprite"/>), and connects to other tiles and entities in the set.
    /// </summary>
    [DataField("cmuAutoTile")]
    public ProtoId<CMUAutoTileSetPrototype>? CMUAutoTile;

    /// <summary>CMU14: connects to this set without morphing itself (keeps <see cref="CMUAnimatedSprite"/>).</summary>
    [DataField("cmuAutoTileGroup")]
    public ProtoId<CMUAutoTileSetPrototype>? CMUAutoTileGroup;
}
