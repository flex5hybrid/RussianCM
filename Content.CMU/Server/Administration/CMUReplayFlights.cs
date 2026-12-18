using System.Linq;
using System.Numerics;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Wieldable;
using Robust.Shared.Map;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    internal readonly record struct ProjectilePoint(int Key, int Map, DateTime At, Vector2 Position, string Prototype,
        byte Facing = 0);
    private readonly List<ProjectilePoint> _projectiles = new();

    public override void Initialize()
    {
        base.Initialize();
        InitializeGround();
        InitializeTerrain();
        InitializePortraits();
        SubscribeLocalEvent<TransformComponent, ItemWieldedEvent>(Wielded, after: [typeof(SharedWieldableSystem)]);
        SubscribeLocalEvent<TransformComponent, ItemUnwieldedEvent>(Lowered, after: [typeof(SharedWieldableSystem)]);
        // The projectile system owns ProjectileComponent's shot handler. Observe the launch transform.
        SubscribeLocalEvent<TransformComponent, ProjectileShotEvent>(OnLaunch);
        SubscribeLocalEvent<ProjectileComponent, BeforeProjectileHitEvent>(OnImpact);
    }

    // Include launch and collision as well as flight samples. A close shot can begin and end in one tick.
    private void OnLaunch(Entity<TransformComponent> ent, ref ProjectileShotEvent args) => RecordEndpoint(ent.Owner);
    private void OnImpact(Entity<ProjectileComponent> ent, ref BeforeProjectileHitEvent args) => RecordEndpoint(ent.Owner);

    private void RecordEndpoint(EntityUid uid)
    {
        if (_historyRound == 0 || _historyRound != _ticker.RoundId || !_config.GetCVar(CCVars.AdminLogsEnabled))
            return;
        RecordProjectile(uid, Transform(uid), DateTime.UtcNow);
    }

    private void CaptureProjectiles(DateTime now)
    {
        var query = EntityQueryEnumerator<ProjectileComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var shot, out var transform))
        {
            if (!shot.ProjectileSpent && shot.Shooter != null && transform.MapID != MapId.Nullspace &&
                !_containers.IsEntityInContainer(uid))
                RecordProjectile(uid, transform, now);
        }
    }

    private void RecordProjectile(EntityUid uid, TransformComponent transform, DateTime at)
    {
        if (_projectiles.Count >= 2048 || transform.MapID == MapId.Nullspace ||
            MetaData(uid).EntityPrototype is not { } proto)
            return;
        var pos = _transform.GetWorldPosition(uid);
        if (float.IsFinite(pos.X) && float.IsFinite(pos.Y))
        {
            // The gun applies the projectile prototype's angle before raising ProjectileShotEvent.
            var facing = unchecked((byte) (int) Math.Round(_transform.GetWorldRotation(uid).Theta * 256 / Math.Tau));
            _projectiles.Add(new(GetNetEntity(uid).Id, (int) transform.MapID, at, pos, proto.ID, facing));
        }
    }

    internal readonly record struct FlashPoint(DateTime At, int Map, string Prototype, int Shooter,
        Vector2 Position, Vector2 Offset, float Rotation);
    private readonly List<FlashPoint> _flashes = new();

    // Called after suppression, ammo overrides and muzzle attachment offsets have
    // resolved. Never infer an effect from the name of a gun or a hit log.
    internal void RecordFlash(EntityUid gun, EntityUid? shooter, MuzzleFlashEvent flash)
    {
        if (_historyRound == 0 || _historyRound != _ticker.RoundId || _flashes.Count >= 512 ||
            !_config.GetCVar(CCVars.AdminLogsEnabled) || TerminatingOrDeleted(gun))
            return;
        var pos = _transform.GetMapCoordinates(gun);
        if (pos.MapId == MapId.Nullspace)
            return;
        var offset = flash.Angle.RotateVec(flash.Offset) + _transform.GetWorldRotation(gun).RotateVec(flash.OriginOffset);
        var track = shooter is { } uid && _trackedActors.Contains(uid) ? GetNetEntity(uid).Id : 0;
        _flashes.Add(new(DateTime.UtcNow, (int) pos.MapId, flash.Prototype, track, pos.Position, offset, (float) flash.Angle.Theta));
    }

    internal static CMUMuzzleFlash[] BuildFlashes(IEnumerable<MotionFrame> frames, CMULogPoint origin, DateTime center)
    {
        var result = new List<CMUMuzzleFlash>();
        var corner = new Vector2(origin.X - MapRadius, origin.Y - MapRadius);
        foreach (var frame in frames)
        {
            if (frame.Flashes == null)
                continue;
            foreach (var flash in frame.Flashes)
            {
                var time = (flash.At - center).TotalMilliseconds;
                var p = flash.Position - corner;
                if (flash.Map != origin.Map || time < -RadiusMs - 400 || time > RadiusMs ||
                    p.X < 0 || p.Y < 0 || p.X >= MapWidth || p.Y >= MapWidth)
                    continue;
                result.Add(new((short) Math.Round(time), flash.Prototype, flash.Shooter, p, flash.Offset, flash.Rotation));
            }
        }
        return result.ToArray();
    }

    internal static CMUFlight[] BuildFlights(IEnumerable<MotionFrame> frames, CMULogPoint center, DateTime at,
        out bool limited)
    {
        limited = false;
        var paths = new Dictionary<int, (string Prototype, List<CMUFlightSample> Samples)>();
        var corner = new Vector2(center.X - MapRadius, center.Y - MapRadius);
        var count = 0;
        foreach (var frame in frames)
        {
            if (frame.Projectiles == null)
                continue;
            foreach (var shot in frame.Projectiles)
            {
                var ms = (shot.At - at).TotalMilliseconds;
                var p = shot.Position - corner;
                if (shot.Map != center.Map || Math.Abs(ms) > RadiusMs ||
                    p.X < 0 || p.Y < 0 || p.X >= MapWidth || p.Y >= MapWidth)
                    continue;
                if (count >= 2400)
                {
                    limited = true;
                    break;
                }
                if (!paths.TryGetValue(shot.Key, out var path))
                {
                    if (paths.Count >= 160)
                    {
                        limited = true;
                        continue;
                    }
                    paths[shot.Key] = path = (shot.Prototype, new List<CMUFlightSample>());
                }
                path.Samples.Add(new((short) Math.Round(ms), (short) (p.X * 32), (short) (p.Y * 32), shot.Facing));
                count++;
            }
        }
        return paths.Values.Select(p => new CMUFlight(p.Prototype, p.Samples.ToArray())).ToArray();
    }
}
