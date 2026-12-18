using System.Numerics;
using Content.Shared.Maps;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Graphics.RSI;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Tiles;

/// <summary>
///     Draws the <see cref="ContentTileDefinition.CMUAnimatedSprite"/> animation over each tile that has one.
///     Runs as a grid overlay just below decals, so decals and entities still draw on top.
/// </summary>
public sealed class CMUAnimatedTileOverlay : GridOverlay
{
    private readonly IEntityManager _entMan;
    private readonly ITileDefinitionManager _tileDefs;
    private readonly IGameTiming _timing;
    private readonly SpriteSystem _sprites;
    private readonly SharedMapSystem _map;
    private readonly SharedTransformSystem _transform;

    private readonly IPrototypeManager _proto;
    private readonly CMUAutoTileSystem _autoTile;

    // Tile type id -> fixed animation, or null when that tile type has none.
    private readonly Dictionary<int, IRsiStateLike?> _states = new();

    // (auto tile set, state) -> animation.
    private readonly Dictionary<(string Set, string State), IRsiStateLike> _autoStates = new();

    public CMUAnimatedTileOverlay(IEntityManager entMan, ITileDefinitionManager tileDefs, IGameTiming timing, IPrototypeManager proto)
    {
        _entMan = entMan;
        _tileDefs = tileDefs;
        _timing = timing;
        _proto = proto;
        _sprites = entMan.System<SpriteSystem>();
        _map = entMan.System<SharedMapSystem>();
        _transform = entMan.System<SharedTransformSystem>();
        _autoTile = entMan.System<CMUAutoTileSystem>();
        ZIndex = -1; // DecalOverlay is 0
    }

    public void ClearCache()
    {
        _states.Clear();
        _autoStates.Clear();
    }

    private IRsiStateLike? GetState(int typeId, EntityUid grid, MapGridComponent gridComp, Vector2i pos)
    {
        if (!_tileDefs.TryGetDefinition(typeId, out var def) || def is not ContentTileDefinition content)
            return null;

        // Morphing tiles pick their state from their neighbours.
        if (content.CMUAutoTile is { } set)
        {
            if (_autoTile.GetTileState(set, grid, gridComp, pos) is not { } stateId ||
                !_proto.TryIndex(set, out var setProto))
            {
                return null;
            }

            if (!_autoStates.TryGetValue((set.Id, stateId), out var auto))
            {
                auto = _sprites.RsiStateLike(new SpriteSpecifier.Rsi(setProto.Sprite, stateId));
                _autoStates[(set.Id, stateId)] = auto;
            }

            return auto;
        }

        if (_states.TryGetValue(typeId, out var state))
            return state;

        state = content.CMUAnimatedSprite is { } sprite ? _sprites.RsiStateLike(sprite) : null;
        _states[typeId] = state;
        return state;
    }

    private Texture GetFrame(IRsiStateLike state)
    {
        var frames = state.AnimationFrameCount;
        if (frames <= 1)
            return state.GetFrame(RsiDirection.South, 0);

        var total = 0f;
        for (var i = 0; i < frames; i++)
        {
            total += state.GetDelay(i);
        }

        if (total <= 0f)
            return state.GetFrame(RsiDirection.South, 0);

        var time = (float) (_timing.RealTime.TotalSeconds % total);
        for (var i = 0; i < frames; i++)
        {
            time -= state.GetDelay(i);
            if (time < 0f)
                return state.GetFrame(RsiDirection.South, i);
        }

        return state.GetFrame(RsiDirection.South, frames - 1);
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (args.MapId == MapId.Nullspace)
            return;

        var uid = Grid.Owner;
        if (!_entMan.TryGetComponent(uid, out TransformComponent? xform) || xform.MapID != args.MapId)
            return;

        var grid = Grid.Comp;
        var handle = args.WorldHandle;
        var drewAny = false;

        var tiles = _map.GetTilesIntersecting(uid, grid, args.WorldBounds);
        while (tiles.MoveNext(out var tileRef))
        {
            if (GetState(tileRef.Tile.TypeId, uid, grid, tileRef.GridIndices) is not { } state)
                continue;

            if (!drewAny)
            {
                handle.SetTransform(_transform.GetWorldMatrix(xform));
                drewAny = true;
            }

            var size = grid.TileSize;
            var origin = new Vector2(tileRef.GridIndices.X * size, tileRef.GridIndices.Y * size);
            handle.DrawTextureRect(GetFrame(state), Box2.FromDimensions(origin, new Vector2(size, size)));
        }

        if (drewAny)
            handle.SetTransform(Matrix3x2.Identity);
    }
}
