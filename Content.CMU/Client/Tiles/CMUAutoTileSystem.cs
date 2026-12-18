using Content.Shared.CMU14.Tiles;
using Content.Shared.Maps;
using Content.Shared.Whitelist;
using Robust.Client.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Tiles;

/// <summary>
///     SS13-style smoothing for <see cref="CMUAutoTileSetPrototype"/> sets (Charon's Crucible lava):
///     anchored entities with <see cref="CMUAutoTileComponent"/> switch sprite state, and tiles with
///     <see cref="ContentTileDefinition.CMUAutoTile"/> are drawn by <see cref="CMUAnimatedTileOverlay"/>
///     with the state picked here, both based on which neighbours are in the same set.
/// </summary>
public sealed partial class CMUAutoTileSystem : EntitySystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private ITileDefinitionManager _tileDefs = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;

    // Connecting entities (catwalks) carry no event of ours when they're built or destroyed,
    // so cached tile states are dropped this often and recomputed for whatever is on screen.
    private static readonly TimeSpan TileStateLifetime = TimeSpan.FromSeconds(1);
    private TimeSpan _nextTileStateClear;

    // Neighbour bits: N E S W, then NE SE SW NW.
    private const int N = 1, E = 2, S = 4, W = 8, NE = 16, SE = 32, SW = 64, NW = 128;

    private static readonly (Vector2i Offset, int Bit)[] Neighbours =
    {
        (new Vector2i(0, 1), N), (new Vector2i(1, 0), E), (new Vector2i(0, -1), S), (new Vector2i(-1, 0), W),
        (new Vector2i(1, 1), NE), (new Vector2i(1, -1), SE), (new Vector2i(-1, -1), SW), (new Vector2i(-1, 1), NW),
    };

    private EntityQuery<CMUAutoTileComponent> _autoQuery;
    private EntityQuery<MapGridComponent> _gridQuery;
    private EntityQuery<SpriteComponent> _spriteQuery;

    // Set id -> chosen state for each of the 256 neighbour masks.
    private readonly Dictionary<string, string[]> _tables = new();

    // Grid -> tile -> state for morphing tiles, filled lazily by the overlay.
    private readonly Dictionary<EntityUid, Dictionary<Vector2i, string>> _tileStates = new();

    // Positions whose own state (and so their neighbours') must be recomputed next frame.
    private readonly HashSet<(EntityUid Grid, Vector2i Pos)> _dirty = new();
    private readonly List<(EntityUid Grid, Vector2i Pos)> _processing = new();

    public override void Initialize()
    {
        base.Initialize();
        _autoQuery = GetEntityQuery<CMUAutoTileComponent>();
        _gridQuery = GetEntityQuery<MapGridComponent>();
        _spriteQuery = GetEntityQuery<SpriteComponent>();

        SubscribeLocalEvent<CMUAutoTileComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CMUAutoTileComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CMUAutoTileComponent, AnchorStateChangedEvent>(OnAnchorChanged);
        SubscribeLocalEvent<TileChangedEvent>(OnTileChanged);
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);
    }

    private void OnStartup(Entity<CMUAutoTileComponent> ent, ref ComponentStartup args)
    {
        MarkAround(Transform(ent));
    }

    private void OnShutdown(Entity<CMUAutoTileComponent> ent, ref ComponentShutdown args)
    {
        MarkAround(Transform(ent));
    }

    private void OnAnchorChanged(Entity<CMUAutoTileComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (args.Detaching)
            return;

        MarkAround(args.Transform, force: true);
    }

    private void OnTileChanged(ref TileChangedEvent args)
    {
        foreach (var change in args.Changes)
        {
            MarkAround(args.Entity.Owner, change.GridIndices);
        }
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<CMUAutoTileSetPrototype>() && !args.WasModified<ContentTileDefinition>())
            return;

        _tables.Clear();
        _tileStates.Clear();
    }

    private void MarkAround(TransformComponent xform, bool force = false)
    {
        if ((!xform.Anchored && !force) || xform.GridUid is not { } grid || !_gridQuery.TryComp(grid, out var gridComp))
            return;

        MarkAround(grid, _map.LocalToTile(grid, gridComp, xform.Coordinates));
    }

    private void MarkAround(EntityUid grid, Vector2i pos)
    {
        _dirty.Add((grid, pos));
        foreach (var (offset, _) in Neighbours)
        {
            _dirty.Add((grid, pos + offset));
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (_timing.RealTime >= _nextTileStateClear)
        {
            _nextTileStateClear = _timing.RealTime + TileStateLifetime;
            _tileStates.Clear();
        }

        if (_dirty.Count == 0)
            return;

        _processing.Clear();
        _processing.AddRange(_dirty);
        _dirty.Clear();

        foreach (var (grid, pos) in _processing)
        {
            if (_tileStates.TryGetValue(grid, out var states))
                states.Remove(pos);

            if (!_gridQuery.TryComp(grid, out var gridComp))
            {
                _tileStates.Remove(grid);
                continue;
            }

            var anchored = _map.GetAnchoredEntities(grid, gridComp, pos);
            while (anchored.MoveNext(out var uid))
            {
                if (!_autoQuery.TryComp(uid, out var auto) ||
                    !auto.Morph ||
                    !_spriteQuery.TryComp(uid, out var sprite) ||
                    GetState(auto.Set, grid, gridComp, pos) is not { } state)
                {
                    continue;
                }

                _sprite.LayerSetRsiState((uid.Value, sprite), 0, state);
            }
        }
    }

    /// <summary>The state a morphing tile at <paramref name="pos"/> should draw, cached until something nearby changes.</summary>
    public string? GetTileState(ProtoId<CMUAutoTileSetPrototype> set, EntityUid grid, MapGridComponent gridComp, Vector2i pos)
    {
        if (!_tileStates.TryGetValue(grid, out var states))
        {
            states = new Dictionary<Vector2i, string>();
            _tileStates[grid] = states;
        }

        if (states.TryGetValue(pos, out var cached))
            return cached;

        if (GetState(set, grid, gridComp, pos) is not { } state)
            return null;

        states[pos] = state;
        return state;
    }

    private string? GetState(ProtoId<CMUAutoTileSetPrototype> set, EntityUid grid, MapGridComponent gridComp, Vector2i pos)
    {
        if (GetTable(set) is not { } table)
            return null;

        var mask = 0;
        foreach (var (offset, bit) in Neighbours)
        {
            if (IsMember(set, grid, gridComp, pos + offset))
                mask |= bit;
        }

        return table[mask];
    }

    private bool IsMember(ProtoId<CMUAutoTileSetPrototype> set, EntityUid grid, MapGridComponent gridComp, Vector2i pos)
    {
        if (_map.TryGetTileRef(grid, gridComp, pos, out var tileRef) &&
            _tileDefs.TryGetDefinition(tileRef.Tile.TypeId, out var def) &&
            def is ContentTileDefinition content &&
            (content.CMUAutoTile == set || content.CMUAutoTileGroup == set))
        {
            return true;
        }

        _proto.TryIndex(set, out var setProto);
        var anchored = _map.GetAnchoredEntities(grid, gridComp, pos);
        while (anchored.MoveNext(out var uid))
        {
            if (TerminatingOrDeleted(uid.Value))
                continue;

            if (_autoQuery.TryComp(uid, out var auto) && auto.Set == set)
                return true;

            if (setProto?.Connect is { } connect && _whitelist.IsWhitelistPass(connect, uid.Value))
                return true;
        }

        return false;
    }

    private string[]? GetTable(ProtoId<CMUAutoTileSetPrototype> set)
    {
        if (_tables.TryGetValue(set, out var table))
            return table;

        if (!_proto.TryIndex(set, out var proto) || proto.States.Count == 0)
            return null;

        var options = new List<(string State, int Mask)>();
        foreach (var state in proto.States)
        {
            var mask = 0;
            foreach (var dir in state.Open)
            {
                mask |= DirectionBit(dir);
            }

            options.Add((state.State, Normalize(mask)));
        }

        table = new string[256];
        for (var mask = 0; mask < 256; mask++)
        {
            var want = Normalize(mask);
            var best = options[0].State;
            var bestScore = int.MaxValue;
            foreach (var (state, open) in options)
            {
                // A wrong side is much worse than a wrong inner corner.
                var diff = want ^ open;
                var score = BitCount(diff & 0x0F) * 16 + BitCount(diff & 0xF0);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = state;
                }
            }

            table[mask] = best;
        }

        _tables[set] = table;
        return table;
    }

    /// <summary>Drops corner bits whose two neighbouring sides aren't both open; the art can't show them.</summary>
    private static int Normalize(int mask)
    {
        if ((mask & (N | E)) != (N | E))
            mask &= ~NE;
        if ((mask & (S | E)) != (S | E))
            mask &= ~SE;
        if ((mask & (S | W)) != (S | W))
            mask &= ~SW;
        if ((mask & (N | W)) != (N | W))
            mask &= ~NW;

        return mask;
    }

    private static int DirectionBit(Direction dir)
    {
        return dir switch
        {
            Direction.North => N,
            Direction.East => E,
            Direction.South => S,
            Direction.West => W,
            Direction.NorthEast => NE,
            Direction.SouthEast => SE,
            Direction.SouthWest => SW,
            Direction.NorthWest => NW,
            _ => 0,
        };
    }

    private static int BitCount(int value)
    {
        var count = 0;
        while (value != 0)
        {
            count += value & 1;
            value >>= 1;
        }

        return count;
    }
}
