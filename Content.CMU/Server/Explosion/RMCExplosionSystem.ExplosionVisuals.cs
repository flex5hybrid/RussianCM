// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using System.Linq;
using System.Numerics;
using Content.Server.CMU14.Explosion;
using Content.Server.Explosion.Components;
using Content.Shared.CMU14.Explosion;
using Content.Shared.Decals;
using Content.Shared.Doors.Components;
using Content.Shared.Explosion;
using Content.Shared.Explosion.Components;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.Tag;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Noise;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

// ReSharper disable CheckNamespace
namespace Content.Server._RMC14.Explosion;

/// <summary>
/// Particle explosions: start the explosion's visual clock, keep its entity alive while the visuals play, and scorch
/// the blast area ring by ring as it expands.
/// </summary>
public sealed partial class RMCExplosionSystem
{
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private ITileDefinitionManager _tileDefinitions = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    private readonly PriorityQueue<PendingScorch, TimeSpan> _pendingScorches = new();

    private void CMUInitializeExplosionVisuals()
    {
        SubscribeLocalEvent<ExplosionVisualsComponent, CMUExplosionVisualsSpawnedEvent>(OnExplosionSpawned);
        SubscribeLocalEvent<ExplosionVisualsComponent, CMUExplosionVisualsFinishedEvent>(OnExplosionFinished);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _pendingScorches.Clear();
    }

    /// <summary>Powered explosion types scorch the blast area themselves, so the one-off scorch skips them.</summary>
    private bool CMUScorchesItself(EntityUid uid)
    {
        return TryComp(uid, out ExplosiveComponent? explosive) &&
               _prototypeManager.TryIndex(explosive.ExplosionType, out var explosionType) &&
               explosionType.PowerPerIntensity > 0;
    }

    private void OnExplosionSpawned(Entity<ExplosionVisualsComponent> ent, ref CMUExplosionVisualsSpawnedEvent args)
    {
        ent.Comp.CMUStartTime = _timing.CurTime;
        ent.Comp.CMUParticlesOverride = args.ParticlesOverride;
        ent.Comp.CMUDirection = args.Direction;
        Dirty(ent);

        if (!_prototypeManager.TryIndex(ent.Comp.ExplosionType, out ExplosionPrototype? type) ||
            type.PowerPerIntensity <= 0)
        {
            return;
        }

        var scorch = type.Scorch;
        var noise = new FastNoiseLite(_random.Next());
        noise.SetNoiseType(FastNoiseLite.NoiseType.OpenSimplex2);
        noise.SetFrequency(scorch.NoiseFrequency);

        var time = _timing.CurTime;
        foreach (var (gridUid, iterations) in ent.Comp.Tiles)
        {
            foreach (var (iteration, tiles) in iterations)
            {
                if (iteration >= ent.Comp.Intensity.Count)
                    continue;

                var power = ent.Comp.Intensity[iteration] * type.PowerPerIntensity;
                var at = time + scorch.RingDelay * iteration;
                var core = iteration <= scorch.CoreRings;
                foreach (var tile in tiles)
                {
                    var density = Math.Clamp(noise.GetNoise(tile.X, tile.Y) * 0.5f + 0.5f, 0f, 1f);
                    _pendingScorches.Enqueue(new PendingScorch(scorch, gridUid, tile, power, density, core), at);
                }
            }
        }
    }

    private void OnExplosionFinished(Entity<ExplosionVisualsComponent> ent, ref CMUExplosionVisualsFinishedEvent args)
    {
        if (!_prototypeManager.TryIndex(ent.Comp.ExplosionType, out ExplosionPrototype? type))
            return;

        var visualLifetime = CMUExplosionVisuals.VisualLifetime(type, ent.Comp.Intensity);
        var remaining = visualLifetime - (_timing.CurTime - ent.Comp.CMUStartTime).TotalSeconds;
        args.Lifetime = Math.Max(args.Lifetime, (float) remaining);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var time = _timing.CurTime;
        while (_pendingScorches.TryPeek(out _, out var at) && at <= time)
        {
            var scorch = _pendingScorches.Dequeue();
            var settings = scorch.Settings;
            var heavyDecals = GetDecals(settings.HeavyDecalTag);
            var lightDecals = GetDecals(settings.LightDecalTag);
            if (heavyDecals.Length == 0 ||
                lightDecals.Length == 0 ||
                !TryComp(scorch.Grid, out MapGridComponent? grid) ||
                RollScorch(settings, scorch.Power) is not { } heavy)
            {
                continue;
            }

            if (!scorch.Core)
            {
                var coverage = Math.Clamp(scorch.Power / settings.FullCoveragePower, settings.MinCoverage, settings.MaxCoverage);
                if (scorch.Density < 1 - coverage)
                    continue;

                if (heavy && scorch.Density < 1 - coverage * 0.5f)
                    heavy = false;
            }

            ScorchTile(settings, (scorch.Grid, grid), scorch.Tile, heavy, heavyDecals, lightDecals);
        }
    }

    private bool? RollScorch(CMUExplosionScorch settings, float power)
    {
        if (power >= settings.HeavyPower)
            return true;

        if (power >= settings.LightPower)
            return _random.Prob((power - settings.LightPower) / (settings.HeavyPower - settings.LightPower));

        return _random.Prob(Math.Max(0, power) / settings.LightPower) ? false : null;
    }

    private void ScorchTile(CMUExplosionScorch settings, Entity<MapGridComponent> grid, Vector2i tile, bool heavy, ProtoId<DecalPrototype>[] heavyDecals, ProtoId<DecalPrototype>[] lightDecals)
    {
        if (!_map.TryGetTileRef(grid, grid.Comp, tile, out var tileRef) ||
            tileRef.Tile.IsEmpty ||
            _tileDefinitions[tileRef.Tile.TypeId] is not ContentTileDefinition { Indestructible: false } ||
            !_decalFloor.HasFloor(grid, grid.Comp, tile)) // CMU14: no decals floating over holes
        {
            return;
        }

        var anchored = _rmcMap.GetAnchoredEntitiesEnumerator(grid, tile);
        while (anchored.MoveNext(out var uid))
        {
            if (_tag.HasTag(uid, WallTag) && !HasComp<DoorComponent>(uid))
                return;
        }

        var coordinates = _map.GridTileToLocal(grid, grid.Comp, tile).Offset(new Vector2(-0.5f, -0.5f));
        var bounds = Box2.CenteredAround(coordinates.Position, new Vector2(settings.Jitter * 2 + 0.1f));
        var existing = _decals.GetDecalsIntersecting(grid, bounds);
        foreach (var (_, decal) in existing)
        {
            if (heavyDecals.Contains(decal.Id))
                return;
        }

        if (!heavy && existing.Any(d => lightDecals.Contains(d.Decal.Id)))
            return;

        if (heavy)
        {
            foreach (var (index, decal) in existing)
            {
                if (lightDecals.Contains(decal.Id))
                    _decals.RemoveDecal(grid, index);
            }
        }

        var decals = heavy ? heavyDecals : lightDecals;
        var decalId = decals[_random.Next(decals.Length)];
        var jitter = new Vector2(
            _random.NextFloat(-settings.Jitter, settings.Jitter),
            _random.NextFloat(-settings.Jitter, settings.Jitter));
        var brightness = _random.NextFloat(settings.MinBrightness, 1f);
        var color = new Color(brightness, brightness, brightness, _random.NextFloat(settings.MinAlpha, 1f));
        _decals.TryAddDecal(decalId, coordinates.Offset(jitter), out _, color, _random.NextAngle(), cleanable: true);
    }

    private readonly record struct PendingScorch(CMUExplosionScorch Settings, EntityUid Grid, Vector2i Tile, float Power, float Density, bool Core);
}
