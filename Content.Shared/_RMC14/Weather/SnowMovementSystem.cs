using Content.Shared.ActionBlocker;
using Content.Shared.Light.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Weather;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;

namespace Content.Shared._RMC14.Weather;

[RegisterComponent, NetworkedComponent, UnsavedComponent, AutoGenerateComponentState]
public sealed partial class SnowMovementComponent : Component
{
    [AutoNetworkedField] public int Depth;
    [AutoNetworkedField] public bool Buried;
    public EntityUid Grid;
    public Vector2i Tile;
    public TimeSpan Release;
}

public sealed partial class SnowMovementSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedWeatherSystem _weather = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    private TimeSpan _next;
    private readonly Dictionary<(EntityUid, Vector2i), bool> _open = new();
    private TimeSpan _expire;
    private readonly Dictionary<EntityUid, (EntityUid Grid, Vector2i Tile, TimeSpan Time)> _positions = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SnowMovementComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<SnowMovementComponent, UpdateCanMoveEvent>(OnCanMove);
    }

    private void OnSpeed(Entity<SnowMovementComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        var speed = SnowLayers.Speed(ent.Comp.Depth);
        args.ModifySpeed(speed, speed);
    }

    private void OnCanMove(Entity<SnowMovementComponent> ent, ref UpdateCanMoveEvent args)
    {
        if (ent.Comp.Buried)
            args.Cancel();
    }

    private int Depth(TransformComponent xform, out WinterSnowComponent? cover, out Vector2i tile, bool landing = false)
    {
        tile = default;
        var grid = xform.ParentUid;
        if (!TryComp(grid, out cover) || !TryComp<MapGridComponent>(grid, out var map) ||
            !_map.TryGetTileRef(grid, map, xform.Coordinates, out var target) || target.Tile.IsEmpty)
            return 0;

        tile = target.GridIndices;
        if (landing || !_open.TryGetValue((grid, tile), out var open))
        {
            TryComp<RoofComponent>(grid, out var roof);
            open = _weather.CanWeatherAffect((grid, map, roof), target);
            _open[(grid, tile)] = open;
        }
        return open ? cover.Depth(tile) : 0;
    }

    public bool TryCushionLanding(EntityUid uid)
    {
        if (!HasComp<MobStateComponent>(uid))
            return false;

        var xform = Transform(uid);
        var depth = Depth(xform, out _, out var tile, true);
        if (!SnowLayers.Cushions(depth))
            return false;

        if (_net.IsServer)
        {
            var state = EnsureComp<SnowMovementComponent>(uid);
            state.Grid = xform.ParentUid;
            state.Tile = tile;
            state.Depth = depth;
            state.Buried = true;
            state.Release = _time.CurTime + TimeSpan.FromSeconds(depth);
            Dirty(uid, state);
            _blocker.UpdateCanMove(uid);
            _speed.RefreshMovementSpeedModifiers(uid);
            _popup.PopupEntity(Loc.GetString("rucm-snow-buried"), uid, uid);
        }

        return true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (_net.IsClient || now < _next)
            return;

        _next = now + TimeSpan.FromSeconds(0.1);
        if (now >= _expire)
        {
            _open.Clear();
            foreach (var id in _positions.Keys)
                if (now - _positions[id].Time > TimeSpan.FromSeconds(1))
                    _positions.Remove(id);
            _expire = now + TimeSpan.FromSeconds(0.5);
        }

        var movers = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (movers.MoveNext(out var uid, out _, out var xform))
        {
            TryComp<SnowMovementComponent>(uid, out var state);
            if (state == null && !HasComp<WinterSnowComponent>(xform.ParentUid))
                continue;

            var depth = Depth(xform, out var cover, out var tile);
            var same = state != null && state.Grid == xform.ParentUid && state.Tile == tile;
            if (state is { Buried: true })
            {
                if (same && SnowLayers.Cushions(depth) && now < state.Release)
                    continue;

                if (same && depth > 0 && now >= state.Release)
                {
                    Clear(xform.ParentUid, cover!, tile);
                    depth = 0;
                }
                state.Buried = false;
                state.Release = default;
                Dirty(uid, state);
                _blocker.UpdateCanMove(uid);
                _popup.PopupEntity(Loc.GetString("rucm-snow-free"), uid, uid);
            }

            if (!TryComp<PhysicsComponent>(uid, out var body) || body.BodyStatus != BodyStatus.OnGround)
                depth = 0;

            if (cover != null && HasComp<ActorComponent>(uid))
            {
                if (depth > 0 && _positions.TryGetValue(uid, out var previous) &&
                    previous.Grid == xform.ParentUid && previous.Tile != tile &&
                    Math.Abs(tile.X - previous.Tile.X) <= 1 && Math.Abs(tile.Y - previous.Tile.Y) <= 1 &&
                    now - previous.Time < TimeSpan.FromSeconds(0.25) &&
                    TryComp<InputMoverComponent>(uid, out var walking) && walking.HasDirectionalMovement && walking.CanMove)
                {
                    cover.Cross(tile);
                    depth = cover.Depth(tile);
                }
                _positions[uid] = (xform.ParentUid, tile, now);
            }

            if (depth == SnowLayers.Maximum && TryComp<InputMoverComponent>(uid, out var mover) &&
                mover.HasDirectionalMovement && mover.CanMove)
            {
                state ??= EnsureComp<SnowMovementComponent>(uid);
                if (!same || state.Release == default)
                {
                    state.Release = now + TimeSpan.FromSeconds(3);
                    _popup.PopupEntity(Loc.GetString("rucm-snow-push"), uid, uid);
                }
                else if (now >= state.Release)
                {
                    Clear(xform.ParentUid, cover!, tile);
                    depth = 0;
                }
            }
            else if (state != null)
                state.Release = default;

            if (depth == 0)
            {
                if (state != null)
                {
                    RemComp<SnowMovementComponent>(uid);
                    _speed.RefreshMovementSpeedModifiers(uid);
                }
                continue;
            }

            state ??= EnsureComp<SnowMovementComponent>(uid);
            state.Grid = xform.ParentUid;
            state.Tile = tile;
            if (state.Depth == depth)
                continue;
            state.Depth = depth;
            Dirty(uid, state);
            _speed.RefreshMovementSpeedModifiers(uid);
        }
    }

    private void Clear(EntityUid grid, WinterSnowComponent cover, Vector2i tile)
    {
        cover.Traffic.Remove(tile);
        cover.ClearedAt[tile] = cover.Snowfall;
        DirtyField(grid, cover, nameof(WinterSnowComponent.ClearedAt));
    }
}
