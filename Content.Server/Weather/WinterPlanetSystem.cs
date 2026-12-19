using Content.Shared.CMU14.PlanetSky; // CMU14
using Content.Server.CMU14.ZLevels.Core;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Weather;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Robust.Shared.Configuration;

namespace Content.Server.Weather;

/// <summary>CMU14: configure the ground cycle after the authored z-levels are attached.</summary>
public sealed partial class WinterPlanetSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private RMCWeatherSystem _weather = default!; // CMU14
    [Dependency] private SharedMapSystem _maps = default!;

    [Dependency] private CMUSharedZLevelsSystem _levels = default!;
    [Dependency] private GameTicker _ticker = default!;
    private float _elapsed;

    // CMU14 Begin: preserve each non-snow planet's authored weather cycle.
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PostGameMapLoad>(OnMapLoaded, after: [typeof(CMUZLevelsSystem)]);
    }

    private void OnMapLoaded(PostGameMapLoad ev)
    {
        if (!CMUClimate.AllowsSnow(ev.GameMap.ID) || !_maps.TryGetMap(ev.Map, out var map))
            return;

        foreach (var floor in _levels.GetAllNetworkMaps(map.Value))
            EnsureComp<CMUSnowClimateComponent>(floor);

        if (_config.GetCVar(WinterCVars.Enabled))
            _weather.ConfigureWinter((map.Value, EnsureComp<RMCWeatherCycleComponent>(map.Value)));
    }
    // CMU14 End

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        _elapsed += frameTime;
        if (_elapsed < 1f)
            return;

        _elapsed %= 1f;
        var minute = _ticker.RunLevel == GameRunLevel.PreRoundLobby ? 0 :
            Math.Max(0, (int) _ticker.RoundDuration().TotalMinutes);
        var enabled = _config.GetCVar(WinterCVars.Enabled);
        var cycles = EntityQueryEnumerator<RMCWeatherCycleComponent>();
        while (cycles.MoveNext(out var source, out _))
        {
            if (Transform(source).MapUid is not { } map)
                continue;

            foreach (var floor in _levels.GetAllNetworkMaps(map))
            {
                if (!enabled || !HasComp<CMUSnowClimateComponent>(floor)) // CMU14
                {
                    RemCompDeferred<WinterSnowComponent>(floor);
                    continue;
                }

                var cover = EnsureComp<WinterSnowComponent>(floor);
                if (cover.TrailChanged)
                {
                    DirtyField(floor, cover, nameof(WinterSnowComponent.ClearedAt));
                    cover.TrailChanged = false;
                }

                if (minute <= cover.Snowfall)
                    continue;

                cover.Snowfall = minute;
                DirtyField(floor, cover, nameof(WinterSnowComponent.Snowfall));
                foreach (var tile in cover.Traffic.Keys)
                    if (minute - cover.Traffic[tile].Minute >= 5)
                        cover.Traffic.Remove(tile);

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
