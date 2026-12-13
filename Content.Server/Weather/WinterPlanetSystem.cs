using Content.Server.CMU14.Round;
using Content.Server.CMU14.ZLevels.Core;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Weather;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Weather;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;

namespace Content.Server.Weather;

/// <summary>Supply a single ground cycle before CMU attaches the other floors.</summary>
public sealed partial class WinterPlanetSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private AuRoundSystem _round = default!;
    [Dependency] private SharedMapSystem _maps = default!;

    [Dependency] private CMUSharedZLevelsSystem _levels = default!;
    [Dependency] private SharedWeatherSystem _weather = default!;
    private float _elapsed;

    // Some voted planets are stations. Only opt in surfaces with authored weather areas.
    private static readonly HashSet<string> Surfaces = new(StringComparer.OrdinalIgnoreCase)
    {
        "banerjeescanal",
        "Flight",
        "cmufortmcneil",
        "hopesretreat",
        "Sheperds",
        "StableGarrisonRedux",
        "StableGarrisonReduxDistress",
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PostGameMapLoad>(OnMapLoaded, before: [typeof(CMUZLevelsSystem)]);
    }

    private void OnMapLoaded(PostGameMapLoad ev)
    {
        if (!_config.GetCVar(WinterCVars.Enabled) ||
            !Surfaces.Contains(ev.GameMap.ID) ||
            !ev.GameMap.ID.Equals(_round.GetSelectedPlanet()?.MapId, StringComparison.OrdinalIgnoreCase) ||
            !_maps.TryGetMap(ev.Map, out var map) ||
            !HasComp<MapGridComponent>(map.Value) ||
            !HasComp<AreaGridComponent>(map.Value))
            return;

        // RMCWeatherSystem initializes the winter schedule on MapInit, including late additions.
        EnsureComp<RMCWeatherCycleComponent>(map.Value);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _elapsed += frameTime;
        if (_elapsed < 1f)
            return;

        var seconds = _elapsed;
        _elapsed = 0;
        var enabled = _config.GetCVar(WinterCVars.Enabled);
        var cycles = EntityQueryEnumerator<RMCWeatherCycleComponent>();
        while (cycles.MoveNext(out var source, out _))
        {
            if (Transform(source).MapUid is not { } map)
                continue;

            var id = Transform(source).MapID;
            var rate = _weather.HasWeather(id, "WeatherSnowfallMedium") ? 1f / 30f :
                _weather.HasWeather(id, "WeatherSnowfallLight") ? 1f / 45f : 0f;
            foreach (var floor in _levels.GetAllNetworkMaps(map))
            {
                if (!enabled)
                {
                    RemCompDeferred<WinterSnowComponent>(floor);
                    continue;
                }

                var cover = EnsureComp<WinterSnowComponent>(floor);
                cover.Elapsed += seconds * rate;
                if (cover.Elapsed < 1f)
                    continue;

                var pulses = (int) cover.Elapsed;
                cover.Elapsed -= pulses;
                cover.Snowfall += pulses;
                DirtyField(floor, cover, nameof(WinterSnowComponent.Snowfall));

                // Once filled, a cleared tile is indistinguishable from untouched snow.
                var changed = false;
                foreach (var tile in cover.ClearedAt.Keys)
                    if (cover.Depth(tile) == SnowLayers.Maximum)
                        changed |= cover.ClearedAt.Remove(tile);

                if (changed)
                    DirtyField(floor, cover, nameof(WinterSnowComponent.ClearedAt));
            }
        }
    }
}
