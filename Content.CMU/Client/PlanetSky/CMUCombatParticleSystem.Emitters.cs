using System.Numerics;
using Content.Client.CMU14.Audio;
using Content.Client._RMC14.Vehicle;
using Content.Shared.CMU14.Dropship.AttachmentPoint;
using Content.Shared.CMU14.Dropship.DirectFire;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Water;
using Content.Shared.CMU14.Audio;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.CMU14.Weapons.Ranged;
using Content.Shared.Projectiles;
using Content.Shared.Shuttles.Components;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Vehicle.Components;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics.Components;

namespace Content.Client.CMU14.PlanetSky;

public sealed partial class CMUCombatParticleSystem
{
    [Dependency] private CMUWindSystem _wind = default!;
    [Dependency] private CMUAcousticSpaceSystem _space = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;

    [Dependency] private VehicleTurretMuzzleOffsetSystem _turrets = default!;

    private readonly Dictionary<EntityUid, Barrel> _barrels = new();
    private readonly Dictionary<EntityUid, Vector2> _fireWind = new();
    private readonly List<EntityUid> _stale = new();
    private readonly Queue<(MapCoordinates Point, double Time)> _landings = new();
    private double _nextEmit;
    private double _nextGust;
    private double _lastDisturbance = double.NegativeInfinity;
    private MapId _disturbedMap;
    private int _step;
    private readonly HashSet<EntityUid> _fixtures = new();
    [Dependency] private EntityLookupSystem _lookup = default!;
    private double Now => _timing.CurTime.TotalSeconds;

    private sealed class Barrel
    {
        public double LastShot;
        public double NextSmoke;
        public float Heat;
        public Vector2 Offset;
        public EntityUid Parent;
        public bool Turret;
        public MapId Map;
    }

    private void InitializeEmitters()
    {
        // Client prediction marks an ejected casing locally. Other clients receive the spent cartridge.
        SubscribeLocalEvent<ProjectileComponent, ComponentStartup>(OnTracer);
        SubscribeLocalEvent<CMUSpentCasingComponent, ComponentStartup>(OnEjected);
        SubscribeLocalEvent<CartridgeAmmoComponent, ComponentStartup>(OnCartridge);
    }

    private void OnTracer(Entity<ProjectileComponent> ent, ref ComponentStartup args)
    {
        if (MetaData(ent).EntityPrototype?.ID.Contains("Tracer", StringComparison.OrdinalIgnoreCase) != true ||
            !TryComp(ent, out Robust.Client.GameObjects.PointLightComponent? light))
            return;

        var lights = EntityManager.System<SharedPointLightSystem>();
        lights.SetCastShadows(ent, false, light);
        if (_disableFlash)
            lights.SetEnabled(ent, false, light);
    }

    public float WildlifeActivity => _disturbedMap == _eye.CurrentEye.Position.MapId
        ? WildlifeRecovery(Now - _lastDisturbance)
        : 1;

    internal static float WildlifeRecovery(double elapsed)
    {
        var t = (float) Math.Clamp((elapsed - 6) / 13, 0, 1);
        return t * t * (3 - 2 * t);
    }

    public void DisturbWildlife()
    {
        _disturbedMap = _eye.CurrentEye.Position.MapId;
        _lastDisturbance = Now;
    }

    private bool NearEye(MapCoordinates point, float radius)
    {
        var eye = _eye.CurrentEye.Position;
        return point.MapId != MapId.Nullspace && point.MapId == eye.MapId &&
               Vector2.DistanceSquared(point.Position, eye.Position) <= radius * radius;
    }

    public CMUImpactSurface Ground(MapCoordinates point)
    {
        if (!_maps.TryFindGridAt(point, out var uid, out var grid))
            return CMUImpactSurface.None;
        var index = _maps.WorldToTile(uid, grid, point.Position);
        if (!_maps.TryGetTileRef(uid, grid, index, out var tile) || tile.Tile.IsEmpty)
            return CMUImpactSurface.None;

        var anchored = _maps.GetAnchoredEntitiesEnumerator(uid, grid, index);
        while (anchored.MoveNext(out var entity))
        {
            if (HasComp<RMCWaterComponent>(entity))
                return CMUImpactSurface.Water;
        }

        return FloorMaterial(_tiles[tile.Tile.TypeId].ID);
    }

    internal static CMUImpactSurface FloorMaterial(string id)
    {
        bool Has(string part) => id.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Has("Water") || Has("River") || Has("Ocean"))
            return CMUImpactSurface.Water;
        if (Has("Snow") || Has("FloorIce") || Has("Frozen"))
            return CMUImpactSurface.Snow;
        if (Has("Dirt") || Has("Sand") || Has("Grass") || Has("Mud") || Has("Ash"))
            return CMUImpactSurface.Dust;
        if (Has("Pavement") || Has("Road") || Has("Asphalt") || Has("Cement"))
            return CMUImpactSurface.Stone;
        if (Has("Wood") || Has("Plank"))
            return CMUImpactSurface.Wood;
        if (Has("Glass"))
            return CMUImpactSurface.Glass;
        if (Has("Plating") || Has("Grate") || Has("Ship") || Has("Catwalk") ||
            Has("Steel") || Has("Metal") || Has("Titanium") || Has("Hull") || Has("Reinforced"))
            return CMUImpactSurface.Metal;
        return CMUImpactSurface.Stone;
    }

    private Vector2 FireWind(EntityUid uid, MapCoordinates center)
    {
        if (!_fireWind.TryGetValue(uid, out var velocity))
            _fireWind[uid] = velocity = _wind.Velocity(center);
        return velocity;
    }

    public void ElectricalSparks(MapCoordinates point)
    {
        if (_disableFlash || _reducedMotion || !NearEye(point, 18))
            return;
        Particles.Wind = _wind.Velocity(point);
        Particles.ShortCircuit(point, Now);
    }

    public Vector2 MuzzleOffset(EntityUid gun, Angle direction, Vector2 offset, Vector2 origin)
    {
        var xform = Transform(gun);
        var mount = xform.ParentUid;
        if (TryComp(mount, out CMUDoorGunVisualComponent? door))
            return direction.ToVec() * door.BarrelLightDistance;
        if (TryComp(gun, out GunshipDirectFireWeaponComponent? direct) &&
            TryComp(mount, out GunshipDirectFirePointComponent? point) && xform.GridUid is { } grid)
        {
            var lateral = HasComp<MohawkChinGunComponent>(mount) ? point.LateralOffset : 0f;
            return _transform.GetWorldRotation(grid).RotateVec(new Vector2(lateral, point.ForwardOffset))
                   + direction.ToVec() * Math.Max(0, direct.MuzzleOffset);
        }
        return direction.RotateVec(offset) + _transform.GetWorldRotation(xform).RotateVec(origin);
    }

    private void HeatBarrel(EntityUid gun, MapCoordinates muzzle)
    {
        if (!NearEye(muzzle, 20) || !TryComp(gun, out TransformComponent? xform))
            return;
        if (!_barrels.TryGetValue(gun, out var state))
        {
            if (_barrels.Count >= 48)
                return;
            _barrels.Add(gun, state = new());
        }
        state.Heat = HeatAfterShot(state.Heat, Now - state.LastShot);
        state.LastShot = Now;
        state.NextSmoke = Now + .23;
        state.Map = muzzle.MapId;
        state.Parent = xform.ParentUid;
        state.Turret = _turrets.TryGetGunPose(gun, null, out var pivot, out var rotation);
        var origin = state.Turret ? _transform.ToMapCoordinates(pivot).Position : _transform.GetWorldPosition(xform);
        var facing = state.Turret ? rotation : _transform.GetWorldRotation(xform);
        state.Offset = (-facing).RotateVec(muzzle.Position - origin);
    }

    internal static float HeatAfterShot(float heat, double elapsed)
        => Math.Clamp(heat - 1.7f * (float) Math.Max(0, elapsed), 0, 9) + 1;

    private void CoolingBarrels(double now)
    {
        _stale.Clear();
        foreach (var (gun, state) in _barrels)
        {
            var heat = state.Heat - (float) (now - state.LastShot) * 1.7f;
            if (heat <= 0 || !TryComp(gun, out TransformComponent? xform) || xform.MapID != state.Map ||
                xform.ParentUid != state.Parent)
            {
                _stale.Add(gun);
                continue;
            }
            if (now < state.NextSmoke || heat < 2.4f)
                continue;
            var origin = _transform.GetWorldPosition(xform);
            var facing = _transform.GetWorldRotation(xform);
            if (state.Turret)
            {
                if (!_turrets.TryGetGunPose(gun, null, out var pivot, out facing))
                    continue;
                origin = _transform.ToMapCoordinates(pivot).Position;
            }
            var tip = origin + facing.RotateVec(state.Offset);
            if (TryComp(state.Parent, out CMUDoorGunVisualComponent? door))
                tip = _transform.GetWorldPosition(state.Parent) +
                      (_transform.GetWorldRotation(state.Parent) + door.AimOffset).ToWorldVec() * door.BarrelLightDistance;
            var point = new MapCoordinates(tip, state.Map);
            state.NextSmoke = now + .28;
            if (!NearEye(point, 20))
                continue;
            Particles.Wind = _wind.Velocity(point);
            Particles.Puff(point, now, new Vector2(.06f, .35f), new(.71f, .76f, .8f, heat * .048f), .64f, 1.2f);
        }
        foreach (var uid in _stale)
            _barrels.Remove(uid);
    }

    private void OnEjected(Entity<CMUSpentCasingComponent> ent, ref ComponentStartup args)
    {
        if (_timing.IsFirstTimePredicted)
            Eject(ent.Owner);
    }

    private void OnCartridge(Entity<CartridgeAmmoComponent> ent, ref ComponentStartup args)
    {
        if (ent.Comp.Spent && !ent.Comp.DeleteOnSpawn && !IsClientSide(ent.Owner) &&
            TryComp(ent, out PhysicsComponent? body) && body.LinearVelocity.LengthSquared() > .1f)
            Eject(ent.Owner);
    }

    private void Eject(EntityUid uid)
    {
        var point = _transform.GetMapCoordinates(uid);
        if (!NearEye(point, 13) || _landings.Count >= 32)
            return;
        var speed = TryComp(uid, out PhysicsComponent? physics) ? physics.LinearVelocity : Vector2.Zero;
        if (speed.LengthSquared() < .01f)
            speed = Vector2.UnitX;
        var kick = Vector2.Normalize(speed) * 1.42f;
        Particles.Wind = _wind.Velocity(point);
        Particles.Brass(point, Now, kick);
        _landings.Enqueue((new MapCoordinates(point.Position + kick * .3f, point.MapId), Now + .3));
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        var now = Now;
        if (now < _nextEmit - 1)
        {
            _barrels.Clear();
            _landings.Clear();
            _nextGust = _nextEmit = now;
            _lastDisturbance = double.NegativeInfinity;
        }
        if (now < _nextEmit)
            return;
        _nextEmit = now + .10;
        if (now >= _nextGust)
        {
            _fireWind.Clear();
            _nextGust = now + .75;
        }
        while (_landings.TryPeek(out var item) && item.Time <= now)
        {
            _landings.Dequeue();
            if (now - item.Time < .35)
                EntityManager.System<CMUCombatReportSystem>().Casing(item.Point);
        }
        CoolingBarrels(now);
        VehicleDust(now);
        if (++_step % 2 == 0)
            RotorWash(now);
        if (!_reducedMotion && _step % 7 == 0)
            Steam(now);
    }

    private void Steam(double now)
    {
        var eye = _eye.CurrentEye.Position;
        if (eye.MapId == MapId.Nullspace)
            return;

        _fixtures.Clear();
        _lookup.GetEntitiesInRange(eye.MapId, eye.Position, 9, _fixtures, LookupFlags.Uncontained);
        var limit = 4;
        foreach (var uid in _fixtures)
        {
            if (!TryComp(uid, out MetaDataComponent? meta) || meta.EntityPrototype is not { } prototype)
                continue;
            var id = prototype.ID;
            var drain = id is "CMUZLevelManholeThroughDown" or "CMUZLevelManholeCoveredThroughDown" or "Drain";
            var vent = id is "RMCMachinePropSmallVent" or "RMCMachinePropSmallVent2" or "RMCMachinePropSmallVent3";
            if (!drain && !vent || !TryComp(uid, out Robust.Client.GameObjects.SpriteComponent? sprite) ||
                !sprite.Visible)
                continue;

            // Stagger short puffs instead of fogging the whole room at once.
            var phase = (_step / 7 + (GetNetEntity(uid).GetHashCode() & 255)) % (vent ? 9 : 17);
            if (phase > 1 || vent && !EntityManager.System<CMUFacilityAudioSystem>().Powered)
                continue;
            var pos = _transform.GetMapCoordinates(uid);
            Particles.Wind = _wind.Velocity(pos);
            Particles.Puff(pos, now, new Vector2(.1f, .46f), new(.8f, .85f, .88f, .32f), .87f, 1.57f);
            if (--limit <= 0)
                break;
        }
        _fixtures.Clear();
    }

    private void VehicleDust(double now)
    {
        var vehicles = EntityQueryEnumerator<CMUVehicleEngineSoundComponent, GridVehicleMoverComponent, MapGridComponent>();
        while (vehicles.MoveNext(out var uid, out var engine, out var mover, out var grid))
        {
            if (!engine.EngineRunning)
                continue;
            var transform = _transform.GetWorldMatrix(uid);
            var center = grid.LocalAABB.Center;
            var origin = _transform.GetMapCoordinates(uid);
            var rear = center - Vector2.UnitY * grid.LocalAABB.Height * .48f;
            var exhaust = new MapCoordinates(Vector2.Transform(rear, transform), origin.MapId);
            if (!NearEye(exhaust, 20))
                continue;
            Particles.Wind = _wind.Velocity(exhaust);
            var back = Vector2.TransformNormal(-Vector2.UnitY, transform);
            if (engine.Rough || _step % 3 == 0)
                Particles.Puff(exhaust, now, back * 1.3f, engine.Rough ? new(.11f, .11f, .11f, .85f)
                    : new(.55f, .57f, .58f, .41f), engine.Rough ? 1.44f : .72f, engine.Rough ? 2.2f : 1.1f);
            var speed = Math.Abs(mover.CurrentSpeed);
            if (speed < .6f)
                continue;
            var side = (_step % 2 == 0 ? 1 : -1) * (grid.LocalAABB.Width * .5f + .15f);
            var track = new MapCoordinates(Vector2.Transform(rear + new Vector2(side, 0), transform), origin.MapId);
            Wake(track, now, back * Math.Clamp(mover.CurrentSpeed, -4, 4), .86f);
        }
    }

    private void RotorWash(double now)
    {
        var ships = EntityQueryEnumerator<DropshipComponent, FTLComponent, MapGridComponent>();
        while (ships.MoveNext(out var uid, out _, out var flight, out var grid))
        {
            if (flight.State is not (FTLState.Starting or FTLState.Arriving or FTLState.Cooldown))
                continue;
            if (flight.State == FTLState.Cooldown && _timing.CurTime - flight.StateTime.Start > TimeSpan.FromSeconds(2))
                continue;
            var transform = _transform.GetWorldMatrix(uid);
            var map = Transform(uid).MapID;
            var bounds = grid.LocalAABB;
            for (var i = 0; i < 6; i++)
            {
                var side = i % 2 == 0 ? 1 : -1;
                var local = bounds.Center + new Vector2(side * (.5f * bounds.Width + .35f), (i / 2 - 1) * bounds.Height * .31f);
                var point = new MapCoordinates(Vector2.Transform(local, transform), map);
                if (NearEye(point, 23))
                    Wake(point, now, Vector2.TransformNormal(new Vector2(side * 7, 0), transform), 2.05f);
            }
        }
    }

    private void Wake(MapCoordinates point, double now, Vector2 speed, float size)
    {
        var ground = Ground(point);
        if (ground == CMUImpactSurface.None)
            return;
        Particles.Wind = _wind.Velocity(point);
        if (ground == CMUImpactSurface.Water)
            Particles.Impact(point, ground, 0, now);
        else
            Particles.Puff(point, now, speed, CMUCombatParticles.Dust(ground), size, 1.22f);
    }
}
