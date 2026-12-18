using Content.Shared.CMU14.Lobby;
using Content.Shared.CMU14.util;
using Content.Shared.Maps;

namespace Content.Server.GameTicking;

public sealed partial class GameTicker
{
    private LobbyOrbitInfo GetLobbyOrbit()
    {
        var preset = CurrentPreset ?? Preset;
        if (preset == null || Decoy != null || _auRoundSystem.IsAwaitingPresetVote() ||
            _auRoundSystem.GetSelectedPlanet() is not { } planet ||
            string.IsNullOrWhiteSpace(planet.MapId) ||
            !_prototypeManager.TryIndex<GameMapPrototype>(planet.MapId, out var map))
            return new();

        // SpawnPointSystem takes its ship/ground routing from the planet. Some planets
        // also define a default OPFOR platoon for modes that only field GOVFOR.
        return new LobbyOrbitInfo
        {
            PlanetId = _auRoundSystem.GetSelectedPlanetId(),
            MapId = map.ID,
            Govfor = preset.RequiresGovforVote
                ? DescribeOrbitSide(_platoonSpawnRuleSystem.LobbyGovfor, planet.GovforInShip,
                    _auRoundSystem.GetSelectedGovforShip())
                : new(),
            Opfor = preset.RequiresOpforVote
                ? DescribeOrbitSide(_platoonSpawnRuleSystem.LobbyOpfor, planet.OpforInShip,
                    _auRoundSystem.GetSelectedOpforShip())
                : new(),
        };
    }

    private LobbyOrbitSide DescribeOrbitSide(PlatoonPrototype? platoon, bool inShip, string? shipId)
    {
        if (platoon is not { ShowInVote: true })
            return new();

        // Do not resolve a hypothetical first ship while a ship vote is still in flight.
        GameMapPrototype? ship = null;
        if (inShip && !string.IsNullOrWhiteSpace(shipId))
            _prototypeManager.TryIndex<GameMapPrototype>(shipId, out ship);

        return new LobbyOrbitSide
        {
            PlatoonId = platoon.ID,
            PlatoonName = Loc.GetString(platoon.Name),
            ShipId = ship?.ID,
            ShipName = ship?.MapName,
            InShip = inShip,
        };
    }
}
