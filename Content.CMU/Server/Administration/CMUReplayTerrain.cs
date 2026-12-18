using Content.Shared.Administration.Logs;
using static Content.Shared.Administration.Logs.CMUIncidentScene;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    // Keep a bounded, round-local reference for routes between logged incidents. All map
    // queries happen during recording. Opening a replay never inspects the present world.
    private const int MaxTerrain = 2048;
    private readonly record struct Region(int Map, int X, int Y)
    {
        public CMULogPoint Center => new(Map, X * Width + Radius, Y * Width + Radius, "", null);
        public static Region At(int map, float x, float y) =>
            new(map, (int) MathF.Floor(x / Width), (int) MathF.Floor(y / Width));
    }

    private readonly Dictionary<Region, (DateTime At, CMUIncidentScene Scene)> _terrain = new();
    private readonly Queue<Region> _nearbyRegions = new();
    private readonly Queue<Region> _outerRegions = new();
    private readonly Queue<Region> _occupiedRegions = new();
    private readonly HashSet<Region> _queuedRegions = new();
    private readonly HashSet<Region> _sampledCenters = new();
    private DateTime _nextTerrain;

    private void ClearTerrain()
    {
        _terrain.Clear();
        _nearbyRegions.Clear();
        _outerRegions.Clear();
        _occupiedRegions.Clear();
        _queuedRegions.Clear();
        _sampledCenters.Clear();
        _nextTerrain = default;
    }

    internal void QueueTerrain(MotionFrame frame)
    {
        foreach (var actor in frame.People)
        {
            var key = Region.At(actor.Map, actor.Position.X, actor.Position.Y);
            if (_sampledCenters.Count >= MaxTerrain || !_sampledCenters.Add(key))
                continue;
            if (!_terrain.ContainsKey(key))
                _occupiedRegions.Enqueue(key);
            if (_terrain.Count >= MaxTerrain)
                break;
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
            {
                var near = new Region(key.Map, key.X + x, key.Y + y);
                if (_queuedRegions.Count < MaxTerrain && !_terrain.ContainsKey(near) && _queuedRegions.Add(near))
                    (Math.Abs(x) <= 1 && Math.Abs(y) <= 1 ? _nearbyRegions : _outerRegions).Enqueue(near);
            }
        }
    }

    internal void SampleTerrain(DateTime now)
    {
        if (now < _nextTerrain || _terrain.Count >= MaxTerrain)
            return;
        // Bound work even at round start, when every occupied room is new.
        while (_occupiedRegions.TryDequeue(out var key) || _nearbyRegions.TryDequeue(out key) ||
               _outerRegions.TryDequeue(out key))
        {
            _queuedRegions.Remove(key);
            if (_terrain.ContainsKey(key) || !_maps.MapExists(new Robust.Shared.Map.MapId(key.Map)))
                continue;
            _nextTerrain = now.AddMilliseconds(40);
            var scene = Capture(key.Center, terrainOnly: true);
            _terrain.Add(key, (now, scene));
            return;
        }
    }

    internal void AddTerrain(int round, CMULogPoint origin, DateTime at, List<AdminLogsEui.Scenery> parts)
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
                !_terrain.TryGetValue(key, out var part) || part.At > at)
                continue;
            parts.Add(new(p, part.Scene, null));
        }
    }
}
