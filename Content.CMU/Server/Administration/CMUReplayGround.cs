using System.Numerics;
using Content.Shared.Administration.Logs;
using Content.Shared.Item;
using Content.Shared.Projectiles;
using Content.Shared.Ghost.Components;
using Content.Shared.Mobs.Components;
using Content.Shared._RMC14.Areas;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;
using Robust.Shared.Map;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    // Store one interval per placement of a loose item or movable prop. Movement
    // within a tick is coalesced so a container transfer never leaves a phantom item.
    private sealed record RestingItem(string Prototype, string Name, int Map, Vector2 Position, byte Facing, DateTime Start)
    {
        public DateTime End = DateTime.MaxValue;
    }

    private readonly HashSet<EntityUid> _changedItems = new();
    private readonly Dictionary<EntityUid, RestingItem> _onGround = new();
    private readonly Dictionary<Region, List<RestingItem>> _ground = new();
    private int _placements;
    private DateTime _groundStart;
    private const int MaxPlacements = 180000;

    private void InitializeGround()
    {
        // Movement and entity lifetime are handled alongside the terrain history.
        SubscribeLocalEvent<ItemComponent, ComponentShutdown>(ItemRemoved);
    }

    private void ItemRemoved(Entity<ItemComponent> ent, ref ComponentShutdown args) => _changedItems.Add(ent.Owner);

    private void ClearGround()
    {
        _changedItems.Clear();
        _onGround.Clear();
        _ground.Clear();
        _placements = 0;
        _groundStart = default;
    }

    internal void FlushGround(DateTime now)
    {
        if (_groundStart == default)
        {
            _groundStart = now;
            var items = EntityQueryEnumerator<TransformComponent>();
            while (items.MoveNext(out var item, out var transform))
            {
                if (!transform.Anchored && transform.MapID != MapId.Nullspace &&
                    (transform.ParentUid == transform.GridUid || transform.ParentUid == transform.MapUid))
                    _changedItems.Add(item);
            }
        }

        foreach (var uid in _changedItems)
        {
            _onGround.TryGetValue(uid, out var before);
            if (!TerminatingOrDeleted(uid) && TryComp(uid, out TransformComponent? xform) &&
                xform.MapID != MapId.Nullspace &&
                (xform.ParentUid == xform.GridUid || xform.ParentUid == xform.MapUid) &&
                (xform.Anchored || HasComp<ItemComponent>(uid) || HasComp<PhysicsComponent>(uid)) &&
                !_containers.IsEntityInContainer(uid) && !HasComp<ProjectileComponent>(uid) &&
                !HasComp<GhostComponent>(uid) && !HasComp<AreaComponent>(uid) && !HasComp<MobStateComponent>(uid) &&
                !HasComp<MapGridComponent>(uid) && !HasComp<MapComponent>(uid) && !IsVehicle(uid) && !IsVehicleMarker(uid) &&
                MetaData(uid).EntityPrototype is { } proto)
            {
                var pos = _transform.GetWorldPosition(uid);
                var map = (int) xform.MapID;
                if (xform.Anchored)
                {
                    _dirtyRegions.Add(Region.At(map, pos.X, pos.Y));
                    if (before != null)
                    {
                        before.End = now;
                        _onGround.Remove(uid);
                    }
                    continue;
                }
                var facing = unchecked((byte) (int) Math.Round(_transform.GetWorldRotation(uid).Theta * 256 / Math.Tau));
                if (before != null && before.Map == map && before.Facing == facing &&
                    Vector2.DistanceSquared(pos, before.Position) < 0.001f)
                    continue;
                if (_placements < MaxPlacements && float.IsFinite(pos.X) && float.IsFinite(pos.Y))
                {
                    var name = Name(uid);
                    var item = new RestingItem(proto.ID, name.Length <= 80 ? name : name[..80], map, pos, facing, now);
                    var region = Region.At(map, pos.X, pos.Y);
                    if (!_ground.TryGetValue(region, out var items))
                        _ground.Add(region, items = new());
                    items.Add(item);
                    _placements++;
                    _onGround[uid] = item;
                    if (before != null)
                        before.End = now;
                    continue;
                }
            }
            if (before != null)
            {
                before.End = now;
                _onGround.Remove(uid);
            }
        }
        _changedItems.Clear();
    }

    internal CMUFloorItem[]? GroundAt(int round, CMULogPoint origin, DateTime at, out bool crowded)
    {
        crowded = false;
        if (_historyRound != round || _groundStart == default || at < _groundStart)
            return null;
        crowded = _placements >= MaxPlacements;
        var region = Region.At(origin.Map, origin.X, origin.Y);
        var result = new List<CMUFloorItem>();
        var corner = new Vector2(origin.X - MapRadius, origin.Y - MapRadius);
        var start = at.AddMilliseconds(-RadiusMs);
        var end = at.AddMilliseconds(RadiusMs);
        for (var ring = 0; ring <= 2; ring++)
        for (var x = -ring; x <= ring; x++)
        for (var y = -ring; y <= ring; y++)
        {
            if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring ||
                !_ground.TryGetValue(new Region(origin.Map, region.X + x, region.Y + y), out var items))
                continue;
            foreach (var item in items)
            {
                if (item.Start > end || item.End <= start)
                    continue;
                var p = item.Position - corner;
                if (p.X < 0 || p.Y < 0 || p.X >= MapWidth || p.Y >= MapWidth)
                    continue;
                if (result.Count == 512)
                {
                    crowded = true;
                    return result.ToArray();
                }
                result.Add(new(item.Prototype, item.Name, (short) (p.X * 32), (short) (p.Y * 32), item.Facing,
                    (short) Math.Max(-RadiusMs, Math.Round((item.Start - at).TotalMilliseconds)),
                    (short) Math.Min(RadiusMs + 1, Math.Round((item.End - at).TotalMilliseconds))));
            }
        }
        return result.ToArray();
    }
}
