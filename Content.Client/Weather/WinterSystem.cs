using System.Numerics;
using Content.Shared._RMC14.Weather;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Light.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Stealth.Components;
using Content.Shared.Weather;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Client.Weather;

public sealed partial class WinterSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedWeatherSystem _weather = default!;
    [Dependency] private CMUSharedZLevelsSystem _levels = default!;
    [Dependency] private IResourceCache _resources = default!;

    private readonly HashSet<EntityUid> _floors = new();
    private readonly Dictionary<EntityUid, Step> _last = new();
    private readonly Queue<Step> _prints = new();
    private readonly Dictionary<(EntityUid, Vector2i), bool> _exposed = new();
    private TimeSpan _refresh;
    private TimeSpan _sample;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(35);
    private readonly record struct Step(EntityUid Grid, Vector2 Position, Vector2 Offset, TimeSpan Time);

    public override void Initialize()
    {
        base.Initialize();
        _overlays.AddOverlay(new SnowOverlay(this, _resources.GetResource<TextureResource>("/Textures/Tiles/Snow/snow.png").Texture));
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<SnowOverlay>();
        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var now = _time.CurTime;
        if (now < _sample && _sample - now > TimeSpan.FromMilliseconds(100))
        {
            _refresh = _sample = TimeSpan.Zero;
            _last.Clear();
            _prints.Clear();
        }
        if (now < _sample)
            return;

        _sample = now + TimeSpan.FromMilliseconds(100);
        if (now >= _refresh)
        {
            _refresh = now + TimeSpan.FromMilliseconds(500);
            _exposed.Clear();
            _floors.Clear();
            if (_config.GetCVar(WinterCVars.Enabled))
            {
                var cycles = EntityQueryEnumerator<RMCWeatherCycleComponent>();
                while (cycles.MoveNext(out var uid, out _))
                    if (Transform(uid).MapUid is { } map)
                        _floors.UnionWith(_levels.GetAllNetworkMaps(map));
            }
        }

        while (_prints.TryPeek(out var oldest) && now - oldest.Time >= Lifetime)
            _prints.Dequeue();

        if (_floors.Count == 0)
        {
            _last.Clear();
            _prints.Clear();
            return;
        }

        var movers = EntityQueryEnumerator<MobMoverComponent, TransformComponent, PhysicsComponent, SpriteComponent>();
        while (movers.MoveNext(out var uid, out _, out var xform, out var body, out var sprite))
        {
            var grid = xform.ParentUid;
            if (!_floors.Contains(grid) || body.BodyStatus != BodyStatus.OnGround ||
                !sprite.AddToTree || HasComp<StealthComponent>(uid))
            {
                _last.Remove(uid);
                continue;
            }

            var pos = xform.LocalPosition;
            if (!_last.TryGetValue(uid, out var last) || last.Grid != grid ||
                Vector2.DistanceSquared(last.Position, pos) > 4)
            {
                _last[uid] = new Step(grid, pos, Vector2.Zero, now);
                continue;
            }

            var delta = pos - last.Position;
            if (delta.LengthSquared() < 0.36f)
                continue;

            var forward = Vector2.Normalize(delta);
            var side = new Vector2(-forward.Y, forward.X);
            if (Vector2.Dot(side, last.Offset) > 0)
                side = -side;

            var step = new Step(grid, pos, side * 0.09f, now);
            _last[uid] = step;
            if (!TryComp<MapGridComponent>(grid, out var comp) ||
                !Exposed(grid, comp, _map.GetTileRef(grid, comp, new EntityCoordinates(grid, pos))))
                continue;

            if (_prints.Count >= 1024)
                _prints.Dequeue();
            _prints.Enqueue(step);
        }

        foreach (var id in _last.Keys)
            if (!Exists(id) || Transform(id).MapID == MapId.Nullspace)
                _last.Remove(id);
    }

    private bool Exposed(EntityUid uid, MapGridComponent grid, TileRef tile)
    {
        if (tile.Tile.IsEmpty)
            return false;
        var key = (uid, tile.GridIndices);
        if (_exposed.TryGetValue(key, out var exposed))
            return exposed;

        TryComp<RoofComponent>(uid, out var roof);
        return _exposed[key] = _weather.CanWeatherAffect((uid, grid, roof), tile);
    }

    private sealed class SnowOverlay(WinterSystem system, Texture texture) : Overlay
    {
        public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (system._floors.Count == 0 || args.MapId == MapId.Nullspace)
                return;

            var uid = system._map.GetMap(args.MapId);
            if (!system._floors.Contains(uid) || !system.TryComp<MapGridComponent>(uid, out var grid))
                return;

            var handle = args.WorldHandle;
            handle.SetTransform(system._transform.GetWorldMatrix(uid));
            var tiles = system._map.GetTilesIntersecting(uid, grid, args.WorldAABB);
            while (tiles.MoveNext(out var tile))
            {
                if (!system.Exposed(uid, grid, tile))
                    continue;

                var index = tile.GridIndices;
                var left = ((index.X * 17 + index.Y * 31) & 0x7fffffff) % 6 * 32;
                var min = (Vector2) index * grid.TileSize;
                handle.DrawTextureRectRegion(texture, new Box2(min, min + new Vector2(grid.TileSize)),
                    Color.White.WithAlpha(0.68f), new UIBox2(left, 0, left + 32, 32));
            }

            foreach (var step in system._prints)
            {
                if (step.Grid != uid || !args.WorldAABB.Contains(step.Position) ||
                    !system.Exposed(uid, grid, system._map.GetTileRef(uid, grid, new EntityCoordinates(uid, step.Position))))
                    continue;

                var alpha = Math.Clamp(1f - (float) ((system._time.CurTime - step.Time) / Lifetime), 0f, 1f);
                var center = step.Position + step.Offset;
                var axis = new Vector2(-step.Offset.Y, step.Offset.X);
                var tint = new Color(0.17f, 0.26f, 0.36f, alpha * 0.64f);
                handle.DrawCircle(center + axis * 0.6f, 0.065f, tint);
                handle.DrawCircle(center - axis * 0.6f, 0.052f, tint);
            }
            handle.SetTransform(Matrix3x2.Identity);
        }
    }
}
