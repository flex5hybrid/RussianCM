using Content.Shared.CMU14.Threats;
using Content.Shared.Maps;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
///     Mapped on a planet insert whose survivor-scaled ghost roles spawn off-world: when a survivor party with one of
///     the <see cref="Groups"/> spawns, the <see cref="Map"/> game map (their ship, the nightmare HIG's LBV Vigilance)
///     is loaded first so its <see cref="CMUSurvivorScaledSpawnerComponent"/> spawners can be used. Each map loads once
///     per round. Parties without those groups leave the insert as it is.
/// </summary>
[RegisterComponent]
public sealed partial class CMUScaledSpawnMapLoaderComponent : Component
{
    [DataField(required: true)]
    public ProtoId<GameMapPrototype> Map;

    /// <summary>scaledSpawns groups that need the map. Empty loads it for any party with scaled spawns.</summary>
    [DataField]
    public HashSet<string> Groups = new();

    /// <summary>
    ///     Area around the marker, in tiles relative to it, cleared when the map loads, e.g. the props of a parked
    ///     dropship whose flying twin lands there instead.
    /// </summary>
    [DataField]
    public Box2? ClearBox;

    /// <summary>Prototype ID prefixes deleted inside <see cref="ClearBox"/>.</summary>
    [DataField]
    public List<string> ClearPrototypes = new();

    /// <summary>
    ///     Floor laid over every tile in <see cref="ClearBox"/> when it is cleared, putting back the ground the parked
    ///     dropship's pad covered. Null leaves the tiles alone.
    /// </summary>
    [DataField]
    public ProtoId<ContentTileDefinition>? ClearTile;

    /// <summary>
    ///     Groups that keep the ship's dropship docked aboard. When the party has none of them (only the ship's handler
    ///     goes up, the team is already groundside) the dropship of <see cref="DropshipFaction"/> starts landed at its
    ///     faction's pad instead.
    /// </summary>
    [DataField]
    public HashSet<string> DockedGroups = new();

    /// <summary>The WhitelistedShuttle faction of the ship's dropship navigation console.</summary>
    [DataField]
    public string? DropshipFaction;
}
