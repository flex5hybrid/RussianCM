using System.Diagnostics;
using System.Numerics;
using Content.Shared.Administration.Logs;
using Content.Shared.Doors.Components;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Projectiles;
using Content.Shared.SubFloor;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using static Content.Shared.Administration.Logs.CMUIncidentScene;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    private readonly record struct Region(int Map, int X, int Y)
    {
        public CMULogPoint Center => new(Map, X * Width + Radius, Y * Width + Radius, "", null);
        public static Region At(int map, float x, float y) =>
            new(map, (int) MathF.Floor(x / Width), (int) MathF.Floor(y / Width));
    }

    // The whole round shares one spatial history. Only the requested viewport goes on
    // the wire. Neither the time page nor the selection of nearby logs owns the map.
    private readonly Dictionary<Region, List<(DateTime At, CMUIncidentScene Scene)>> _terrain = new();
    private readonly Queue<Region> _mapRegions = new();
    private readonly Queue<Region> _nearbyRegions = new();
    private readonly Queue<Region> _occupiedRegions = new();
    private readonly HashSet<Region> _queuedRegions = new();
    private readonly HashSet<Region> _priority = new();
    private readonly HashSet<Region> _sampledCenters = new();
    private readonly HashSet<Region> _dirtyRegions = new();
    private readonly HashSet<Region> _pendingRefresh = new();
    private readonly Dictionary<EntityUid, Region> _fixtures = new();
    private readonly Dictionary<EntityUid, (int Map, Matrix3x2 Transform, HashSet<Region> Regions)> _grids = new();
    private DateTime _nextGridCheck;

    private void InitializeTerrain()
    {
        SubscribeLocalEvent<TileChangedEvent>(TilesChanged);
        SubscribeLocalEvent<AnchorStateChangedEvent>(ChangedAnchor);
        EntityManager.EntityInitialized += AddedToMap;
        EntityManager.EntityDeleted += RemovedFromMap;
        EntityManager.EntityDirtied += FixtureChanged;
        _transform.OnGlobalMoveEvent += MovedOnMap;
    }

    private void ShutdownTerrain()
    {
        EntityManager.EntityInitialized -= AddedToMap;
        EntityManager.EntityDeleted -= RemovedFromMap;
        EntityManager.EntityDirtied -= FixtureChanged;
        _transform.OnGlobalMoveEvent -= MovedOnMap;
    }

    private void ClearTerrain()
    {
        _terrain.Clear();
        _levelHistory.Clear();
        _mapRegions.Clear();
        _nearbyRegions.Clear();
        _occupiedRegions.Clear();
        _queuedRegions.Clear();
        _priority.Clear();
        _sampledCenters.Clear();
        _dirtyRegions.Clear();
        _pendingRefresh.Clear();
        _fixtures.Clear();
        _grids.Clear();
        _nextGridCheck = default;
    }

    private void TilesChanged(ref TileChangedEvent args)
    {
        if (_historyRound == 0)
            return;
        foreach (var change in args.Changes)
        {
            var world = _maps.GridTileToWorld(args.Entity.Owner, args.Entity.Comp, change.GridIndices);
            var key = Region.At((int) world.MapId, world.X, world.Y);
            if (_terrain.ContainsKey(key))
                _dirtyRegions.Add(key);
            else if (_queuedRegions.Add(key))
                _mapRegions.Enqueue(key);
        }
    }

    private void ChangedAnchor(ref AnchorStateChangedEvent args)
    {
        if (_historyRound == 0)
            return;
        // Bolting or unbolting a fixture in place does not always move it.
        if (_fixtures.Remove(args.Entity, out var key))
            _dirtyRegions.Add(key);
        _changedItems.Add(args.Entity);
    }

    private void AddedToMap(Entity<MetaDataComponent> entity)
    {
        if (_historyRound != 0)
            _changedItems.Add(entity.Owner);
    }

    private void RemovedFromMap(Entity<MetaDataComponent> entity)
    {
        if (_fixtures.Remove(entity.Owner, out var key))
            _dirtyRegions.Add(key);
        if (_onGround.ContainsKey(entity.Owner))
            _changedItems.Add(entity.Owner);
        if (_grids.Remove(entity.Owner, out var grid))
            _dirtyRegions.UnionWith(grid.Regions);
    }

    private void FixtureChanged(Entity<MetaDataComponent> entity)
    {
        // Only re-sample recorded fixtures with changing visual state. A machine's
        // power usage, for example, must not produce a map snapshot on every tick.
        if (_fixtures.TryGetValue(entity.Owner, out var key) &&
            (HasComp<DoorComponent>(entity.Owner) || HasComp<SubFloorHideComponent>(entity.Owner)))
            _dirtyRegions.Add(key);
    }

    private void MovedOnMap(ref MoveEvent args)
    {
        if (_historyRound == 0)
            return;
        if (_trackedActors.Contains(args.Sender))
            _movedActors.Add(args.Sender);
        if (_fixtures.Remove(args.Sender, out var old))
            _dirtyRegions.Add(old);
        if (!HasComp<MobStateComponent>(args.Sender) &&
            !HasComp<ProjectileComponent>(args.Sender))
            _changedItems.Add(args.Sender);
    }

    // Scan the actual tile set once per new/stopped grid, including rooms that have
    // never had a player or an incident. No rectangular scans across empty space.
    private void IndexGrids(DateTime now)
    {
        if (now < _nextGridCheck)
            return;
        _nextGridCheck = now.AddSeconds(2);
        CaptureLevels(now);
        var grids = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (grids.MoveNext(out var uid, out var grid, out var xform))
        {
            if (xform.MapID == MapId.Nullspace || grid.ChunkCount == 0)
                continue;
            var matrix = _transform.GetWorldMatrix(uid);
            var map = (int) xform.MapID;
            if (_grids.TryGetValue(uid, out var old))
            {
                if (old.Map == map && old.Transform == matrix)
                    continue;
                _dirtyRegions.UnionWith(old.Regions);
            }
            var keys = new HashSet<Region>();
            foreach (var tile in _maps.GetAllTiles(uid, grid))
            {
                var pos = Vector2.Transform((new Vector2(tile.GridIndices.X, tile.GridIndices.Y) +
                    new Vector2(0.5f)) * grid.TileSize, matrix);
                var key = Region.At(map, pos.X, pos.Y);
                if (!keys.Add(key))
                    continue;
                if (_terrain.ContainsKey(key))
                    _dirtyRegions.Add(key);
                else if (_queuedRegions.Add(key))
                    _mapRegions.Enqueue(key);
            }
            _grids[uid] = (map, matrix, keys);
        }
    }

    internal void QueueTerrain(MotionFrame frame)
    {
        foreach (var actor in frame.People)
        {
            var key = Region.At(actor.Map, actor.Position.X, actor.Position.Y);
            if (!_sampledCenters.Add(key))
                continue;
            if (!_terrain.ContainsKey(key))
                _occupiedRegions.Enqueue(key);
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
            {
                var near = new Region(key.Map, key.X + x, key.Y + y);
                if (!_terrain.ContainsKey(near) && _priority.Add(near))
                    _nearbyRegions.Enqueue(near);
            }
        }
    }

    internal void SampleTerrain(DateTime now)
    {
        IndexGrids(now);
        foreach (var dirty in _dirtyRegions)
        {
            if (_pendingRefresh.Add(dirty))
                _occupiedRegions.Enqueue(dirty);
        }
        _dirtyRegions.Clear();
        var start = Stopwatch.GetTimestamp();
        // Keep the main thread responsive during round start and mass destruction.
        var count = 0;
        while (_occupiedRegions.TryDequeue(out var key) || _nearbyRegions.TryDequeue(out key) ||
               _mapRegions.TryDequeue(out key))
        {
            var refresh = _pendingRefresh.Remove(key);
            _queuedRegions.Remove(key);
            _priority.Remove(key);
            if ((!refresh && _terrain.ContainsKey(key)) || !_maps.MapExists(new MapId(key.Map)))
                continue;

            var scene = Capture(key.Center, terrainOnly: true);
            if (!_terrain.TryGetValue(key, out var history))
                _terrain.Add(key, history = new());
            if (history.Count == 0 || !SameTerrain(history[^1].Scene, scene))
                history.Add((now, scene));
            if (++count >= 12 || Stopwatch.GetElapsedTime(start).TotalMilliseconds >= 1.5)
                break;
        }
    }

    // Save membership with the terrain. Map ids need not be consecutive, and the
    // live network may have changed or been deleted by the time a log is reviewed.
    private readonly record struct LevelState(DateTime At, EntityUid Network, int Depth);
    private readonly Dictionary<int, List<LevelState>> _levelHistory = new();

    private void CaptureLevels(DateTime now)
    {
        var present = new HashSet<int>();
        var maps = EntityQueryEnumerator<CMUZLevelMapComponent, MapComponent>();
        while (maps.MoveNext(out _, out var level, out var map))
        {
            if (!level.NetworkUid.IsValid() || map.MapId == MapId.Nullspace)
                continue;
            var key = (int) map.MapId;
            present.Add(key);
            if (!_levelHistory.TryGetValue(key, out var history))
                _levelHistory.Add(key, history = new());
            if (history.Count == 0 || history[^1].Network != level.NetworkUid || history[^1].Depth != level.Depth)
                history.Add(new(now, level.NetworkUid, level.Depth));
        }
        foreach (var (id, history) in _levelHistory)
        {
            if (!present.Contains(id) && history[^1].Network.IsValid())
                history.Add(new(now, EntityUid.Invalid, 0));
        }
    }

    internal CMUReplayLevel[]? RecordedLevels(int round, CMULogPoint origin, DateTime at)
    {
        if (round != _historyRound || !_levelHistory.TryGetValue(origin.Map, out var current))
            return null;
        var network = current.FindLast(state => state.At <= at).Network;
        if (!network.IsValid())
            return null;
        var levels = new List<CMUReplayLevel>();
        foreach (var (map, history) in _levelHistory)
        {
            var level = history.FindLast(state => state.At <= at);
            if (level.Network == network && (map == origin.Map || HasTerrain(round, origin with { Map = map }, at)))
                levels.Add(new(map, level.Depth));
        }
        levels.Sort(static (a, b) => a.Depth.CompareTo(b.Depth));
        return levels.Count < 2 ? null : levels.ToArray();
    }

    private static bool SameTerrain(CMUIncidentScene a, CMUIncidentScene b) =>
        a.Tiles.AsSpan().SequenceEqual(b.Tiles) && a.Variants.AsSpan().SequenceEqual(b.Variants) &&
        a.Floors.AsSpan().SequenceEqual(b.Floors) && a.Objects.AsSpan().SequenceEqual(b.Objects) &&
        a.Poses.AsSpan().SequenceEqual(b.Poses) && a.Symbols.AsSpan().SequenceEqual(b.Symbols) &&
        a.Decals.AsSpan().SequenceEqual(b.Decals);

    internal bool HasTerrain(int round, CMULogPoint point, DateTime at) =>
        round == _historyRound && _terrain.TryGetValue(Region.At(point.Map, point.X, point.Y), out var parts) &&
        parts.Count != 0 && parts[0].At <= at;

    internal void AddTerrain(int round, CMULogPoint origin, DateTime at, List<AdminLogsEui.Scenery> parts,
        DateTime? page = null)
    {
        if (round != _historyRound)
            return;
        var center = Region.At(origin.Map, origin.X, origin.Y);
        const int distance = CMUIncidentReplay.MapRadius + Radius;
        // Innermost first so that the area label and the object budget favour the camera.
        for (var ring = 0; ring <= 2; ring++)
        for (var x = -ring; x <= ring; x++)
        for (var y = -ring; y <= ring; y++)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring)
                continue;
            var key = new Region(origin.Map, center.X + x, center.Y + y);
            var p = key.Center;
            if (Math.Abs(p.X - origin.X) > distance || Math.Abs(p.Y - origin.Y) > distance ||
                !_terrain.TryGetValue(key, out var history))
                continue;
            var index = history.FindLastIndex(part => part.At <= at);
            if (index >= 0)
                parts.Add(new(p, page == null ? history[index].Scene :
                    TimedFixtures(history, page.Value, history[index].Scene), null, true));
        }
    }

    private readonly record struct Fixture(int Cell, CMUSceneSymbol Symbol, byte X, byte Y, byte Facing);

    // One 9×9 region can change several times during a page. Keep one placement
    // per distinct layer and transmit only its visibility transitions. Counts keep
    // identical objects stacked at the same position distinct.
    internal static CMUIncidentScene TimedFixtures(List<(DateTime At, CMUIncidentScene Scene)> history,
        DateTime center, CMUIncidentScene reference)
    {
        var start = center.AddMilliseconds(-CMUIncidentReplay.RadiusMs);
        var end = center.AddMilliseconds(CMUIncidentReplay.RadiusMs);
        var first = Math.Max(0, history.FindLastIndex(p => p.At <= start));
        if (first + 1 >= history.Count || history[first + 1].At > end)
            return reference;

        var tileChanges = new List<CMUTileChange>();
        var changedTiles = new HashSet<ushort>();
        var counts = new Dictionary<Fixture, int>();
        var active = new HashSet<(Fixture, int)>();
        var next = new HashSet<(Fixture, int)>();
        var states = new Dictionary<(Fixture Placement, int Copy), (bool Initial, List<short> Changes)>();
        for (var i = first; i < history.Count && history[i].At <= end; i++)
        {
            var (time, scene) = history[i];
            var millis = (short) Math.Clamp(Math.Round((time - center).TotalMilliseconds),
                -CMUIncidentReplay.RadiusMs, CMUIncidentReplay.RadiusMs);
            if (i > first)
            {
                var previous = history[i - 1].Scene;
                for (ushort cell = 0; cell < scene.Tiles.Length; cell++)
                {
                    var before = FloorAt(previous, cell);
                    var after = FloorAt(scene, cell);
                    if (before == after)
                        continue;
                    if (changedTiles.Add(cell))
                        tileChanges.Add(new(cell, -CMUIncidentReplay.RadiusMs, before.Floor, before.Variant));
                    tileChanges.Add(new(cell, millis, after.Floor, after.Variant));
                }
            }

            counts.Clear();
            next.Clear();
            for (var j = 0; j < scene.Objects.Length / 2; j++)
            {
                var symbol = scene.Symbols[scene.SymbolAt(j)];
                var p = j * 3;
                var fixture = scene.Poses is { } poses && p + 2 < poses.Length
                    ? new Fixture(scene.CellAt(j), symbol, poses[p], poses[p + 1], poses[p + 2])
                    : new Fixture(scene.CellAt(j), symbol, 16, 16, 0);
                var copy = counts.GetValueOrDefault(fixture);
                counts[fixture] = copy + 1;
                var key = (fixture, copy);
                next.Add(key);
                if (!states.TryGetValue(key, out var state))
                    states.Add(key, state = (i == first, new()));
                if (i != first && !active.Contains(key))
                    state.Changes.Add(millis);
            }
            foreach (var old in active)
            {
                if (!next.Contains(old))
                    states[old].Changes.Add(millis);
            }
            (active, next) = (next, active);
        }

        var symbols = new Dictionary<CMUSceneSymbol, int>();
        var cells = new List<ushort>();
        var objects = new List<byte>();
        var positions = new List<byte>();
        var timings = new List<CMUFixtureTiming>();
        foreach (var (key, state) in states)
        {
            var placement = key.Placement;
            if (state.Changes.Count > 0)
                timings.Add(new(cells.Count, state.Initial, state.Changes.ToArray()));
            if (!symbols.TryGetValue(placement.Symbol, out var id))
                symbols.Add(placement.Symbol, id = symbols.Count);
            cells.Add((ushort) placement.Cell);
            objects.Add((byte) (id >> 8));
            objects.Add((byte) id);
            positions.AddRange([placement.X, placement.Y, placement.Facing]);
        }
        if (tileChanges.Count > 0)
            reference = reference with { TileChanges = tileChanges.ToArray() };
        if (timings.Count == 0)
            return reference;
        var palette = new CMUSceneSymbol[symbols.Count];
        foreach (var (symbol, id) in symbols)
            palette[id] = symbol;
        return reference with
        {
            Symbols = palette, Objects = objects.ToArray(), ReplayCells = cells.ToArray(),
            Poses = positions.ToArray(), Fixtures = timings.ToArray(),
        };
    }

    private static (string? Floor, byte Variant) FloorAt(CMUIncidentScene scene, int cell)
    {
        var index = scene.Tiles[cell] - 1;
        return (index < 0 ? null : scene.Floors[index], scene.Variants?[cell] ?? 0);
    }
}
