using Content.Server.CMU14.Round;
using Content.Server.CMU14.ZLevels.Core;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Weather;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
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
    [Dependency] private GameTicker _ticker = default!;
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
                if (!enabled)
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
