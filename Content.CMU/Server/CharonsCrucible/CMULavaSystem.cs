using System.Linq;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Vehicle;
using Content.Shared._RMC14.Xenonids.Acid;
using Content.Shared.Atmos.Components;
using Content.Shared.CMU14.CharonsCrucible;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction.Events;
using Content.Shared.Item;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Throwing;
using Content.Shared.Vehicle.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.CharonsCrucible;

/// <summary>
/// Lava tiles (<see cref="CMULavaTile"/>, CM13 /turf/open/fire_colony/hot_lava). Mobs wading in get the burn
/// message and hiss, a 10% warning about the drag, catch fire on every lava tile they step onto, take heat
/// damage while they stay, and are slowed (<see cref="CMUInLavaComponent"/>). The heat damage ignores every
/// resistance, so armour, heat suits and fire immunity don't stop it; heat suits only keep the flames off. CM13's chance to get stuck is
/// replaced by the heavy slowdown. Items left in the lava catch fire and burn away
/// (<see cref="CMULavaBurningComponent"/>). Vehicles driving over lava burn out their wheels or tracks first
/// (<see cref="CMULavaTile.VehicleWheelDamage"/>), then the hull (<see cref="CMULavaTile.VehicleDamage"/>), unless
/// lava-protected like the RT-01. Anything in the lava's cover
/// whitelist (catwalks) makes a tile safe.
/// </summary>
public sealed partial class CMULavaSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;
    [Dependency] private CMUInLavaSystem _inLava = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private VehicleWheelSystem _wheels = default!;

    private EntityQuery<CMULavaProtectionComponent> _protectionQuery;
    private EntityQuery<MobStateComponent> _mobStateQuery;
    private EntityQuery<ThrownItemComponent> _thrownQuery;

    private static readonly TimeSpan MobCheckInterval = TimeSpan.FromSeconds(0.2);
    private static readonly TimeSpan BurnCheckInterval = TimeSpan.FromSeconds(0.5);
    private TimeSpan _nextMobCheck;
    private TimeSpan _nextBurnCheck;
    private readonly HashSet<EntityUid> _dropped = new();

    /// <summary>Vehicles currently over lava, and when they next burn.</summary>
    private readonly Dictionary<EntityUid, TimeSpan> _vehiclesInLava = new();
    private readonly List<EntityUid> _vehiclesLeft = new();

    public override void Initialize()
    {
        _protectionQuery = GetEntityQuery<CMULavaProtectionComponent>();
        _mobStateQuery = GetEntityQuery<MobStateComponent>();
        _thrownQuery = GetEntityQuery<ThrownItemComponent>();

        SubscribeLocalEvent<ItemComponent, LandEvent>(OnLand);
        SubscribeLocalEvent<ItemComponent, StopThrowEvent>(OnStopThrow);
        SubscribeLocalEvent<ItemComponent, DroppedEvent>(OnDropped);
        SubscribeLocalEvent<ItemComponent, EntParentChangedMessage>(OnParentChanged);
        SubscribeLocalEvent<CMULavaBurningComponent, ComponentShutdown>(OnBurningShutdown);
    }

    // Thrown items fly over lava without catching; they burn where they come down, or where they skid to a stop.
    private void OnLand(Entity<ItemComponent> ent, ref LandEvent args)
    {
        TryIgnite(ent, landing: true);
    }

    private void OnStopThrow(Entity<ItemComponent> ent, ref StopThrowEvent args)
    {
        TryIgnite(ent, landing: true);
    }

    // Checked next tick: throwing drops the item first, and it shouldn't light on the thrower's tile.
    private void OnDropped(Entity<ItemComponent> ent, ref DroppedEvent args)
    {
        _dropped.Add(ent);
    }

    // Spilled onto the floor some other way (out of a dead mob's pockets, a bag, a crate): same check next tick.
    private void OnParentChanged(Entity<ItemComponent> ent, ref EntParentChangedMessage args)
    {
        if (args.Transform.GridUid is { } grid && args.Transform.ParentUid == grid)
            _dropped.Add(ent);
    }

    private void OnBurningShutdown(Entity<CMULavaBurningComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Effect is { } effect && !TerminatingOrDeleted(effect))
            QueueDel(effect);
    }

    private bool CanBurn(EntityUid item)
    {
        if (!HasComp<ItemComponent>(item) ||
            _mobStateQuery.HasComp(item) ||
            _protectionQuery.HasComp(item) ||
            TerminatingOrDeleted(item))
        {
            return false;
        }

        // Whatever acid can't melt (objectives, intel) lava doesn't take either.
        return !TryComp(item, out CorrodibleComponent? corrodible) || corrodible.IsCorrodible;
    }

    /// <param name="landing">The item is coming down from a throw, so still counts as thrown.</param>
    public void TryIgnite(EntityUid item, bool landing = false)
    {
        if (HasComp<CMULavaBurningComponent>(item) ||
            !landing && _thrownQuery.HasComp(item) ||
            !CanBurn(item) ||
            !_inLava.TryGetLavaUnder(item, out var lava, out _))
        {
            return;
        }

        var burning = AddComp<CMULavaBurningComponent>(item);
        burning.BurnsAt = _timing.CurTime + lava.ItemBurnTime;
        burning.Effect = SpawnAttachedTo(lava.ItemBurnEffect, new EntityCoordinates(item, default));
        Dirty(item, burning);

        _popup.PopupEntity(Loc.GetString(lava.ItemIgnitePopup, ("item", item)), item, PopupType.SmallCaution);
        _audio.PlayPvs(lava.BurnSound, item);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_dropped.Count > 0)
        {
            foreach (var dropped in _dropped)
            {
                TryIgnite(dropped);
            }

            _dropped.Clear();
        }

        var now = _timing.CurTime;
        if (now >= _nextMobCheck)
        {
            _nextMobCheck = now + MobCheckInterval;
            UpdateMobs(now);
            UpdateVehicles(now);
        }

        if (now >= _nextBurnCheck)
        {
            _nextBurnCheck = now + BurnCheckInterval;
            UpdateBurningItems(now);
        }
    }

    private void UpdateMobs(TimeSpan now)
    {
        var mobs = EntityQueryEnumerator<MobStateComponent, TransformComponent>();
        while (mobs.MoveNext(out var uid, out _, out _))
        {
            // Leaping or thrown over the lava doesn't count until they come down.
            var inLava = !_thrownQuery.HasComp(uid) & _inLava.TryGetLavaUnder(uid, out var lava, out var position);
            TryComp(uid, out CMUInLavaComponent? wading);

            if (!inLava)
            {
                if (wading != null)
                    RemCompDeferred<CMUInLavaComponent>(uid);

                continue;
            }

            if (wading == null)
            {
                wading = AddComp<CMUInLavaComponent>(uid);
                wading.NextDamageAt = now + lava.DamageEvery;

                _popup.PopupEntity(Loc.GetString(lava.BurnPopup), uid, uid, PopupType.MediumCaution);
                _audio.PlayPvs(lava.BurnSound, uid);

                if (_random.Prob(lava.WarnChance))
                    _popup.PopupEntity(Loc.GetString(lava.WarnPopup), uid, uid, PopupType.SmallCaution);
            }

            _inLava.SetSpeedModifier((uid, wading), lava.SpeedModifier * SpeedMultiplier(uid, lava));

            // Each new lava tile waded onto sets them alight again, like each CM13 lava turf entered.
            // A heat suit (CMULavaProtection) keeps the flames off, but not the lava's own burn below.
            if (wading.LastTile != position)
            {
                wading.LastTile = position;
                if (!_protectionQuery.HasComp(uid))
                    Ignite(uid, position.Grid, lava);
            }

            if (now < wading.NextDamageAt)
                continue;

            wading.NextDamageAt = now + lava.DamageEvery;
            if (_mobState.IsDead(uid))
                continue;

            var damage = lava.Damage;
            foreach (var multiplier in lava.Multipliers)
            {
                if (_whitelist.IsWhitelistPass(multiplier.Whitelist, uid))
                {
                    damage = damage * multiplier.Multiplier;
                    break;
                }
            }

            // Molten rock burns through any armour, heat suit or fire immunity.
            _damageable.TryChangeDamage(uid, damage, ignoreResistances: true);
        }
    }

    private float SpeedMultiplier(EntityUid uid, CMULavaTile lava)
    {
        foreach (var multiplier in lava.SpeedMultipliers)
        {
            if (_whitelist.IsWhitelistPass(multiplier.Whitelist, uid))
                return multiplier.Multiplier;
        }

        return 1f;
    }

    private void UpdateVehicles(TimeSpan now)
    {
        _vehiclesLeft.Clear();
        foreach (var uid in _vehiclesInLava.Keys)
        {
            if (TerminatingOrDeleted(uid))
                _vehiclesLeft.Add(uid);
        }

        foreach (var uid in _vehiclesLeft)
        {
            _vehiclesInLava.Remove(uid);
        }

        var vehicles = EntityQueryEnumerator<GridVehicleMoverComponent, TransformComponent>();
        while (vehicles.MoveNext(out var uid, out _, out var xform))
        {
            if (_protectionQuery.HasComp(uid) || !TryGetLavaUnderVehicle(uid, xform, out var lava))
            {
                _vehiclesInLava.Remove(uid);
                continue;
            }

            if (!_vehiclesInLava.TryGetValue(uid, out var next))
            {
                // Rolling in sizzles; the first burn lands a tick later, like a mob wading in.
                _vehiclesInLava[uid] = now + lava.DamageEvery;
                _audio.PlayPvs(lava.BurnSound, uid);
                continue;
            }

            if (now < next)
                continue;

            _vehiclesInLava[uid] = now + lava.DamageEvery;

            // Wheels and tracks take it first; the hull only burns once none of them still work.
            if (_wheels.HasAnyFunctionalWheel(uid))
            {
                _wheels.DamageWheels(uid, lava.VehicleWheelDamage);
                continue;
            }

            _damageable.TryChangeDamage(uid, lava.VehicleDamage);
        }
    }

    /// <summary>Any uncovered lava tile under the vehicle's footprint, not just its centre.</summary>
    private bool TryGetLavaUnderVehicle(EntityUid uid, TransformComponent xform, out CMULavaTile lava)
    {
        lava = default!;
        if (xform.GridUid is not { } grid ||
            xform.ParentUid != grid ||
            !TryComp(grid, out MapGridComponent? gridComp))
        {
            return false;
        }

        // Shrunk a little so a hull only brushing the lava's edge doesn't count.
        // A box under 0.4 across would turn inside out, so it's left as it is.
        var aabb = _lookup.GetWorldAABB(uid, xform);
        if (aabb.Width > 0.4f && aabb.Height > 0.4f)
            aabb = aabb.Enlarged(-0.2f);
        var tiles = _map.GetTilesIntersecting(grid, gridComp, aabb);
        while (tiles.MoveNext(out var tile))
        {
            if (_inLava.TryGetLava((grid, gridComp), tile.GridIndices, out lava))
                return true;
        }

        return false;
    }

    private void Ignite(EntityUid uid, EntityUid source, CMULavaTile lava)
    {
        if (lava.IgniteIntensity <= 0 || !HasComp<DamageableComponent>(uid))
            return;

        var flammable = new Entity<FlammableComponent?>(uid, null);
        if (!Resolve(flammable, ref flammable.Comp, false) ||
            !_flammable.CanBeIgnited(uid, source, lava.IgniteIntensity))
        {
            return;
        }

        var wasOnFire = _flammable.IsOnFire(flammable);
        if (!_flammable.Ignite(flammable, lava.IgniteIntensity, lava.IgniteDuration, null))
            return;

        // Matches walking into a tile fire: the first catch hits once at full intensity.
        if (!wasOnFire && _flammable.IsOnFire(flammable))
            _flammable.DamageFromFire(uid, flammable.Comp.Damage * lava.IgniteIntensity);
    }

    private void UpdateBurningItems(TimeSpan now)
    {
        var query = EntityQueryEnumerator<CMULavaBurningComponent>();
        while (query.MoveNext(out var uid, out var burning))
        {
            // Pulled out, picked up by something that ignores the block, or bridged over: it's saved.
            if (!CanBurn(uid) || !_inLava.TryGetLavaUnder(uid, out var lava, out _))
            {
                RemCompDeferred<CMULavaBurningComponent>(uid);
                continue;
            }

            if (now < burning.BurnsAt)
                continue;

            // Things inside burn with it, except what acid couldn't touch either.
            if (TryComp(uid, out StorageComponent? storage))
            {
                foreach (var contained in storage.Container.ContainedEntities.ToArray())
                {
                    if (TryComp(contained, out CorrodibleComponent? corrodible) && !corrodible.IsCorrodible)
                        _container.Remove(contained, storage.Container);
                }
            }

            _popup.PopupCoordinates(Loc.GetString(lava.ItemMeltPopup, ("item", uid)), Transform(uid).Coordinates,
                PopupType.SmallCaution);
            QueueDel(uid);
        }
    }
}
