using Content.Shared._RMC14.Armor;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.CMU14.Audio;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Explosion.Components;
using Content.Shared.Projectiles;
using Content.Shared.Vehicle.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Audio;

public sealed class CMUCabinAudioSystem : EntitySystem
{
    [Dependency] private CMUSharedZLevelsSystem _levels = default!;
    [Dependency] private IGameTiming _timing = default!;
    private readonly Dictionary<EntityUid, TimeSpan> _nextHit = new();
    private TimeSpan _nextSample;

    public override void Initialize()
    {
        SubscribeLocalEvent<VehicleInteriorLoadedEvent>(OnLoaded);
        SubscribeLocalEvent<CMUCabinAcousticsComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CMUTankBlastProfileComponent, ProjectileHitTargetEvent>(OnProjectile);
        SubscribeLocalEvent<DropshipHijackLandedEvent>(OnHijack);
    }

    private void OnHijack(ref DropshipHijackLandedEvent args)
    {
        foreach (var deck in _levels.GetAllNetworkMaps(args.Map))
            EnsureComp<CMUHijackAcousticsComponent>(deck);
    }

    private void OnLoaded(ref VehicleInteriorLoadedEvent args)
    {
        var cabin = EnsureComp<CMUCabinAcousticsComponent>(args.MapUid);
        cabin.Tank = HasComp<CMUTankBlastProfileComponent>(args.Vehicle);
        Dirty(args.MapUid, cabin);
    }

    private void OnShutdown(Entity<CMUCabinAcousticsComponent> ent, ref ComponentShutdown args)
    {
        _nextHit.Remove(ent.Owner);
    }

    public override void Update(float frameTime)
    {
        if (_timing.CurTime < _nextSample)
            return;
        _nextSample = _timing.CurTime + TimeSpan.FromSeconds(.2);
        var tanks = EntityQueryEnumerator<CMUTankBlastProfileComponent, VehicleInteriorComponent>();
        while (tanks.MoveNext(out var vehicle, out _, out var interior))
        {
            var map = interior.Map;
            if (!TryComp(map, out CMUCabinAcousticsComponent? cabin) || !cabin.Tank)
                continue;
            var running = TryComp(vehicle, out CMUVehicleEngineSoundComponent? engine) && engine.EngineRunning;
            var rough = running && engine!.Rough;
            var load = running && TryComp(vehicle, out GridVehicleMoverComponent? mover)
                ? (byte) Math.Clamp(MathF.Round(MathF.Abs(mover.CurrentSpeed) * 8 / MathF.Max(1, mover.MaxSpeed)), 0, 8)
                : (byte) 0;
            if (cabin.Running == running && cabin.Rough == rough && cabin.Load == load)
                continue;

            cabin.Running = running;
            cabin.Rough = rough;
            cabin.Load = load;
            Dirty(map, cabin);
        }
    }

    private void OnProjectile(Entity<CMUTankBlastProfileComponent> tank, ref ProjectileHitTargetEvent args)
    {
        if (!TryComp(tank.Owner, out VehicleInteriorComponent? interior))
            return;
        var map = interior.Map;
        var projectile = args.Projectile;
        if (!TryComp(map, out CMUCabinAcousticsComponent? cabin) ||
            !cabin.Tank || !TryComp(map, out TransformComponent? inside) || inside.MapID == Robust.Shared.Map.MapId.Nullspace)
            return;

        var piercing = new CMGetArmorPiercingEvent(tank.Owner);
        RaiseLocalEvent(projectile, ref piercing);
        var kind = HasComp<ExplosiveComponent>(projectile) ? CMUArmorSound.Explosive :
            piercing.Piercing >= 20 ? CMUArmorSound.Penetrator : CMUArmorSound.SmallArms;
        if (kind == CMUArmorSound.SmallArms && _nextHit.TryGetValue(map, out var until) && _timing.CurTime < until)
            return;
        _nextHit[map] = _timing.CurTime + TimeSpan.FromSeconds(.11);
        RaiseNetworkEvent(new CMUArmorSoundEvent(kind, GetNetEntity(map)), Filter.BroadcastMap(inside.MapID));
    }
}
