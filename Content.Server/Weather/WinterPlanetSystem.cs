using Content.Server.CMU14.Round;
using Content.Server.CMU14.ZLevels.Core;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Weather;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;

namespace Content.Server.Weather;

/// <summary>Supply a single ground cycle before CMU attaches the other floors.</summary>
public sealed partial class WinterPlanetSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private AuRoundSystem _round = default!;
    [Dependency] private SharedMapSystem _maps = default!;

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
}
