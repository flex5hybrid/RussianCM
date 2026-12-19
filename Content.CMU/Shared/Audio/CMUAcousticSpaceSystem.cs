using Content.Shared.Light.Components;
using Content.Shared.Weather;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.Audio;

/// <summary>Sample the emitting and receiving tiles independently, including roofs and area overrides.</summary>
public sealed partial class CMUAcousticSpaceSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedWeatherSystem _weather = default!;

    public bool Enclosed(MapCoordinates position)
    {
        if (!_map.TryFindGridAt(position, out var uid, out var grid) ||
            !_map.TryGetTileRef(uid, grid, _map.WorldToTile(uid, grid, position.Position), out var tile))
            return false;

        return !_weather.CanWeatherAffect((uid, grid, CompOrNull<RoofComponent>(uid)), tile);
    }
}
