// RuCM changes — CFB-04: traversal uses the mover, body mass and size instead of a movement lock.
using Content.Shared._RMC14.Stun;
using Content.Shared.Light.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Vehicle.Components;
using Content.Shared.Weather;
using Robust.Shared.Configuration;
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
    // RuCM changes — CFB-04: share the same multiplier between client prediction and the server.
    [AutoNetworkedField] public float Speed = 1f;
}

public sealed partial class SnowMovementSystem : EntitySystem
{
    [Dependency] private INetManager _net = default!;
    [Dependency] private IGameTiming _time = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedWeatherSystem _weather = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    // RuCM changes — CFB-04: traversal is disabled independently of snowfall.
    [Dependency] private IConfigurationManager _config = default!;
    private bool _enabled;
    private TimeSpan _next;
    private readonly Dictionary<(EntityUid, Vector2i), bool> _open = new();
    private TimeSpan _expire;
    private readonly Dictionary<EntityUid, (EntityUid Grid, Vector2i Tile, TimeSpan Time)> _positions = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SnowMovementComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        Subs.CVar(_config, WinterCVars.SnowTraversal, OnTraversalChanged, true); // RuCM changes — CFB-04
    }

    private void OnSpeed(Entity<SnowMovementComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (_enabled) // RuCM changes — CFB-04
            args.ModifySpeed(ent.Comp.Speed, ent.Comp.Speed); // RuCM changes
    }

    // RuCM changes — CFB-04: restore movement immediately when operators disable traversal.
    private void OnTraversalChanged(bool enabled)
    {
        _enabled = enabled;
        if (enabled)
            return;

        _open.Clear();
        _positions.Clear();
        var states = AllEntityQuery<SnowMovementComponent>();
        while (states.MoveNext(out var uid, out _))
        {
            if (_net.IsServer)
                RemComp<SnowMovementComponent>(uid);

            _speed.RefreshMovementSpeedModifiers(uid);
        }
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
        // RuCM changes — CFB-04: a deep drift can cushion a landing without trapping the mob.
        return _enabled && HasComp<MobStateComponent>(uid) &&
               SnowLayers.Cushions(Depth(Transform(uid), out _, out _, landing: true));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _time.CurTime;
        if (!_enabled || _net.IsClient || now < _next) // RuCM changes — CFB-04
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

        // RuCM changes — CFB-04: only entities with input movers need a terrain speed modifier.
        var movers = EntityQueryEnumerator<InputMoverComponent, PhysicsComponent, TransformComponent>();
        while (movers.MoveNext(out var uid, out var mover, out var body, out var xform))
        {
            TryComp<SnowMovementComponent>(uid, out var state);
            if (state == null && !HasComp<WinterSnowComponent>(xform.ParentUid))
                continue;

            // RuCM changes — CFB-04: airborne movers do not compact covered ground.
            var depth = Depth(xform, out var cover, out var tile);
            if (body.BodyStatus != BodyStatus.OnGround)
                depth = 0;

            if (cover != null && HasComp<ActorComponent>(uid))
            {
                if (depth > 0 && _positions.TryGetValue(uid, out var previous) &&
                    previous.Grid == xform.ParentUid && previous.Tile != tile &&
                    Math.Abs(tile.X - previous.Tile.X) <= 1 && Math.Abs(tile.Y - previous.Tile.Y) <= 1 &&
                    now - previous.Time < TimeSpan.FromSeconds(0.25) &&
                    mover.HasDirectionalMovement && mover.CanMove) // RuCM changes — CFB-04
                {
                    cover.Cross(tile);
                    depth = cover.Depth(tile);
                }
                _positions[uid] = (xform.ParentUid, tile, now);
            }

            // RuCM changes — CFB-04: remove the forced stop and timer-based clearing of deep snow.

            if (depth == 0)
            {
                if (state != null)
                {
                    RemComp<SnowMovementComponent>(uid);
                    _speed.RefreshMovementSpeedModifiers(uid);
                }
                continue;
            }

            // RuCM changes — CFB-04: combine mass, creature size and vehicle grip.
            var resistance = Math.Clamp((body.Mass - 15f) / 100f, 0f, 0.55f);
            if (TryComp<RMCSizeComponent>(uid, out var size) && size.Size >= RMCSizes.Big)
                resistance = Math.Max(resistance, 0.65f);
            if (HasComp<VehicleComponent>(uid))
                resistance = Math.Max(resistance, 0.8f);

            var speed = SnowLayers.Speed(depth, resistance);
            state ??= EnsureComp<SnowMovementComponent>(uid);
            if (state.Depth == depth && state.Speed == speed)
                continue;

            state.Depth = depth;
            state.Speed = speed;
            Dirty(uid, state);
            _speed.RefreshMovementSpeedModifiers(uid);
        }
    }
}
