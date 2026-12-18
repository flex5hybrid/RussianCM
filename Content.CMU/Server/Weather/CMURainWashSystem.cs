using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Fluids.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Light.Components;
using Content.Shared.StatusEffectNew.Components;
using Content.Shared.Weather;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Weather;

[RegisterComponent]
public sealed partial class CMURainWashComponent : Component
{
    [DataField]
    public float UnitsPerTick = 5f;
}

/// <summary>Wash a little of every reagent away, only on tiles exposed to active rain.</summary>
public sealed partial class CMURainWashSystem : EntitySystem
{
    [Dependency] private SharedWeatherSystem _weather = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private IGameTiming _timing = default!;

    private readonly Dictionary<EntityUid, float> _rates = new();
    private TimeSpan _nextWash;

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextWash)
            return;

        _nextWash = _timing.CurTime + TimeSpan.FromSeconds(10);
        _rates.Clear();
        var weather = EntityQueryEnumerator<CMURainWashComponent, StatusEffectComponent, TransformComponent>();
        while (weather.MoveNext(out var uid, out var rain, out var status, out var xform))
        {
            var rate = rain.UnitsPerTick * _weather.GetWeatherPercent((uid, status));
            if (rate > 0)
                _rates[xform.ParentUid] = Math.Max(rate, _rates.GetValueOrDefault(xform.ParentUid));
        }

        if (_rates.Count == 0)
            return;

        var puddles = EntityQueryEnumerator<PuddleComponent, TransformComponent>();
        while (puddles.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid is not { } map || !_rates.TryGetValue(map, out var rate) ||
                xform.GridUid is not { } grid || xform.ParentUid != grid ||
                !TryComp<MapGridComponent>(grid, out var gridComp))
                continue;

            var tile = _map.GetTileRef(grid, gridComp, xform.Coordinates);
            if (!_weather.CanWeatherAffect((grid, gridComp, CompOrNull<RoofComponent>(grid)), tile) ||
                !_solutions.TryGetSolution(uid, "puddle", out var solution, out var contents))
                continue;

            _solutions.SplitSolution(solution.Value, FixedPoint2.Min(contents.Volume, FixedPoint2.New(rate)));
        }
    }
}
