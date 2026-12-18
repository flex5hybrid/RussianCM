using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Lobby;

/// <summary>Only public selections. PlanetId is an entity prototype and MapId is its gameMap.</summary>
[Serializable, NetSerializable]
public sealed record LobbyOrbitInfo
{
    public string? PlanetId { get; init; }
    public string? MapId { get; init; }
    public LobbyOrbitSide Govfor { get; init; } = new();
    public LobbyOrbitSide Opfor { get; init; } = new();
}

/// <summary>
/// Public staging information, never a live position. InShip is the spawn route configured
/// for this side. A ship can still be awaiting its vote even when that route is shipside.
/// </summary>
[Serializable, NetSerializable]
public sealed record LobbyOrbitSide
{
    public string? PlatoonId { get; init; }
    public string? PlatoonName { get; init; }
    public string? ShipId { get; init; }
    public string? ShipName { get; init; }
    public bool? InShip { get; init; }
}
