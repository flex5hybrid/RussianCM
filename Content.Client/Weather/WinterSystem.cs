using System.Numerics;
using Content.Shared._RMC14.Weather;
using Content.Shared._RMC14.Flora;
using Content.Shared.Light.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Stealth.Components;
using Content.Shared.Sprite;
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
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private IResourceCache _resources = default!;

    private readonly HashSet<EntityUid> _floors = new();
    private readonly Dictionary<EntityUid, Step> _last = new();
    private readonly Queue<Step> _prints = new();
    private readonly Dictionary<(EntityUid, Vector2i), bool> _exposed = new();
    internal const string GrassShader = "RuCMSnowGrass";
    private const string CanopyShader = "RuCMSnowCanopy";
    private int _floraBatch;
    private TimeSpan _refresh;
    private TimeSpan _sample;
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(35);
    private readonly record struct Step(EntityUid Grid, Vector2 Position, Vector2 Offset, TimeSpan Time, int Snowfall = 0);

    public override void Initialize()
    {
        base.Initialize();
        var texture = _resources.GetResource<TextureResource>("/Textures/Tiles/Snow/snow.png").Texture;
        _overlays.AddOverlay(new SnowOverlay(this, texture));
        _overlays.AddOverlay(new BurialOverlay(this, texture));
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<BurialOverlay>();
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
                var covers = EntityQueryEnumerator<WinterSnowComponent>();
                while (covers.MoveNext(out var uid, out _))
                    _floors.Add(uid);
            }
        }

        // Spread roof lookups for dense vegetation across five samples.
        _floraBatch = (_floraBatch + 1) % 5;
        RefreshTreeSnow();
        RefreshGrassSnow();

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
            _prints.Enqueue(step with { Snowfall = Comp<WinterSnowComponent>(grid).Snowfall });
        }

        foreach (var id in _last.Keys)
            if (!Exists(id) || Transform(id).MapID == MapId.Nullspace)
                _last.Remove(id);
    }

    private bool Exposed(EntityUid uid, MapGridComponent grid, TileRef tile)
    {
        if (tile.Tile.IsEmpty || !TryComp<WinterSnowComponent>(uid, out var cover) || cover.Depth(tile.GridIndices) == 0)
            return false;
        return HasOpenSky(uid, grid, tile);
    }

    private bool HasOpenSky(EntityUid uid, MapGridComponent grid, TileRef tile)
    {
        var key = (uid, tile.GridIndices);
        if (_exposed.TryGetValue(key, out var exposed))
            return exposed;

        TryComp<RoofComponent>(uid, out var roof);
        return _exposed[key] = _weather.CanWeatherAffect((uid, grid, roof), tile);
    }

    private void RefreshGrassSnow()
    {
        var grasses = EntityQueryEnumerator<TallGrassOcclusionComponent, SpriteComponent, TransformComponent>();
        while (grasses.MoveNext(out var uid, out _, out var sprite, out var xform))
        {
            if ((uint) uid.GetHashCode() % 5 != _floraBatch ||
                !_sprites.TryGetLayer((uid, sprite), 0, out var layer, false))
                continue;

            var ours = layer.ShaderPrototype?.Id == GrassShader;
            if (!ours && (layer.Shader != null || layer.ShaderPrototype != null))
                continue;

            var gridId = xform.ParentUid;
            var snowy = _floors.Contains(gridId) && TryComp<MapGridComponent>(gridId, out var grid) &&
                _map.TryGetTileRef(gridId, grid, xform.Coordinates, out var tile) && Exposed(gridId, grid, tile);
            if (snowy == ours)
                continue;

            if (snowy)
                sprite.LayerSetShader(0, GrassShader);
            else
                sprite.LayerSetShader(0, null, null);
        }
    }

    private void RefreshTreeSnow()
    {
        var trees = EntityQueryEnumerator<SpriteFadeComponent, SpriteComponent, TransformComponent>();
        while (trees.MoveNext(out var uid, out _, out var sprite, out var xform))
        {
            if ((uint) uid.GetHashCode() % 5 != _floraBatch ||
                !_sprites.TryGetLayer((uid, sprite), 0, out var layer, false))
                continue;

            var ours = layer.ShaderPrototype?.Id == CanopyShader;
            if (!ours && (layer.Shader != null || layer.ShaderPrototype != null))
                continue;

            var path = layer.ActualRsi?.Path.CanonPath;
            var tree = path != null && (path.EndsWith("/flora_trees.rsi", StringComparison.Ordinal) ||
                                        path.EndsWith("/flora_treeslarge.rsi", StringComparison.Ordinal));
            if (!tree && !ours)
                continue;

            // The canopy keeps its snow when the path around the trunk is shoveled.
            var gridId = xform.ParentUid;
            var snowy = tree && _floors.Contains(gridId) &&
                TryComp<MapGridComponent>(gridId, out var grid) &&
                _map.TryGetTileRef(gridId, grid, xform.Coordinates, out var tile) &&
                !tile.Tile.IsEmpty && HasOpenSky(gridId, grid, tile);

            if (snowy == ours)
                continue;

            if (snowy)
                sprite.LayerSetShader(0, CanopyShader);
            else
                sprite.LayerSetShader(0, null, null);
        }
    }

    private sealed class BurialOverlay(WinterSystem system, Texture texture) : Overlay
    {
        public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

        protected override void Draw(in OverlayDrawArgs args)
        {
            var query = system.EntityQueryEnumerator<SnowMovementComponent, TransformComponent, SpriteComponent>();
            while (query.MoveNext(out var uid, out var snow, out var xform, out var sprite))
            {
                if (!snow.Buried || xform.MapID != args.MapId || !sprite.AddToTree ||
                    system.HasComp<StealthComponent>(uid))
                    continue;

                var pos = system._transform.GetWorldPosition(uid);
                if (!args.WorldAABB.Contains(pos))
                    continue;

                var handle = args.WorldHandle;
                for (var i = 0; i < 8; i++)
                {
                    var height = 13 + snow.Depth + 2 * Math.Min(i, 7 - i);
                    var start = pos + new Vector2(i * 4 - 16, -16) / 32f;
                    var end = start + new Vector2(4, height) / 32f;
                    handle.DrawTextureRectRegion(texture, new Box2(start, end), Color.White,
                        new UIBox2(4 * i, 32 - height, 4 * i + 4, 32));
                    handle.DrawRect(new Box2(start, start + new Vector2(4, 3) / 32f),
                        new Color(0.39f, 0.54f, 0.73f, 0.68f));
                }
            }
        }
    }

    private sealed class SnowOverlay(WinterSystem system, Texture texture) : Overlay
    {
        public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowEntities;

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (system._floors.Count == 0 || args.MapId == MapId.Nullspace)
                return;

            var uid = system._map.GetMap(args.MapId);
            if (!system._floors.Contains(uid) || !system.TryComp<MapGridComponent>(uid, out var grid) ||
                !system.TryComp<WinterSnowComponent>(uid, out var cover))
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
                var depth = cover.Depth(index);
                var size = grid.TileSize;
                var max = min + new Vector2(size);
                // Depth changes the tint, never the opacity of the snow surface.
                var shade = (SnowLayers.Maximum - depth) / 7f;
                var tint = new Color(1f - 0.16f * shade, 1f - 0.10f * shade, 1f - 0.04f * shade, 1f);
                handle.DrawTextureRectRegion(texture, new Box2(min, max),
                    tint, new UIBox2(left, 0, left + 32, 32));

                // Render a blue cut face and bright lip along steps down to the south.
                var drop = depth - cover.Depth(index - new Vector2i(0, 1));
                if (drop > 0)
                {
                    var top = min.Y + drop * size / 32f;
                    handle.DrawRect(new Box2(min.X, min.Y, max.X, top), new Color(0.34f, 0.51f, 0.68f, 0.66f));
                    handle.DrawRect(new Box2(min.X, top, max.X, top + size / 32f), Color.White.WithAlpha(0.86f));
                }

                // Small wind ridges remain visible even on a fully buried plain.
                var seed = unchecked((uint) (index.X * 7919 ^ index.Y * 104729));
                seed ^= seed >> 7;
                if (depth >= 4 && seed % 6 == 0)
                {
                    var pixel = size / 32f;
                    var origin = min + new Vector2(3 + (seed >> 5) % 8, 6 + (seed >> 10) % 12) * pixel;
                    var shadow = new Color(0.52f, 0.67f, 0.81f, 0.66f);
                    var light = Color.White.WithAlpha(0.88f);
                    // Stepped silhouette aligned to the 32-pixel tile, with a shaded lee side.
                    for (var strip = 0; strip < 5; strip++)
                    {
                        var height = 1 + (2 - Math.Abs(2 - strip)) * (depth - 2) / 3;
                        var start = origin + new Vector2(strip * 4, strip / 2) * pixel;
                        handle.DrawRect(new Box2(start, start + new Vector2(4, height) * pixel), shadow);
                        var crest = start + new Vector2(0, height) * pixel;
                        handle.DrawRect(new Box2(crest, crest + new Vector2(4, 2) * pixel), light);
                    }
                }
            }

            foreach (var step in system._prints)
            {
                if (step.Grid != uid || step.Snowfall != cover.Snowfall || !args.WorldAABB.Contains(step.Position) ||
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
