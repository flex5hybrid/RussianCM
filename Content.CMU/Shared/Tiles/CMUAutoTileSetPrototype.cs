using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared.CMU14.Tiles;

/// <summary>
///     A set of RSI states that "morph" to fit their neighbours, like smoothed turfs in SS13:
///     each tile or entity in the set picks the state whose <see cref="CMUAutoTileState.Open"/> sides
///     best match which neighbouring tiles also belong to the set.
/// </summary>
[Prototype("cmuAutoTileSet")]
public sealed partial class CMUAutoTileSetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    /// <summary>The RSI holding every state below.</summary>
    [DataField(required: true)]
    public ResPath Sprite;

    [DataField(required: true)]
    public List<CMUAutoTileState> States = new();

    /// <summary>
    ///     Anchored entities that count as part of the set without drawing anything, so the art runs straight
    ///     into them instead of edging off (lava flowing on under a catwalk).
    /// </summary>
    [DataField]
    public EntityWhitelist? Connect;
}

[DataDefinition]
public sealed partial class CMUAutoTileState
{
    [DataField(required: true)]
    public string State = string.Empty;

    /// <summary>
    ///     The sides and corners where this art continues into a neighbour of the same set.
    ///     A corner only counts when both sides next to it are open too.
    /// </summary>
    [DataField]
    public List<Direction> Open = new();
}
