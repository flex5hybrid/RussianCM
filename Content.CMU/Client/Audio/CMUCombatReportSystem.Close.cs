using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using Content.Shared.CMU14.Audio;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Client.CMU14.Audio;

public sealed partial class CMUCombatReportSystem
{
    private readonly List<EntityUid> _closeSounds = new();
    private readonly List<EntityUid> _incomingShells = new();
    private TimeSpan _nextSnap;
    private TimeSpan _nextImpact;
    private TimeSpan _nextCase;
    private TimeSpan _nextShake;
    private TimeSpan _nextDive;
    private TimeSpan _recoverAt;
    private EntityUid? _shakenPlayer;

    // Only duck the soundscape and distant mix. Keep radio, speech and nearby combat cues audible.
    public float AmbienceGain => _player.LocalEntity == _shakenPlayer
        ? RecoveryGain((float) (_recoverAt - _timing.CurTime).TotalSeconds)
        : 1f;

    internal static float RecoveryGain(float remaining)
    {
        var fade = Math.Clamp(remaining / 1.45f, 0f, 1f);
        return 1f - .75f * fade * fade * (3f - 2f * fade);
    }

    private void CloseBlast(CMUCombatReportEvent ev, EntityCoordinates source, float distance, float walls, bool indoors)
    {
        var range = ev.Kind == CMUReportKind.Shell ? 15f : 9f;
        if (distance >= range)
            return;

        var strength = (1f - distance / range) * (walls >= .75f ? .56f : 1f);
        if (ev.AcrossFloors)
            strength *= MathF.Pow(.54f, ev.Levels) * MathF.Pow(.5f, ev.Barriers);
        var now = _timing.CurTime;
        var recover = now + TimeSpan.FromSeconds(strength * 1.8f);
        if (recover > _recoverAt || _shakenPlayer != _player.LocalEntity)
        {
            _shakenPlayer = _player.LocalEntity;
            _recoverAt = recover;
        }

        if (now < _nextShake || strength < .09f)
            return;

        _nextShake = now + TimeSpan.FromMilliseconds(490);
        PlayDetail(indoors ? "rattle" : "shed", source, strength * .28f, range,
            _random.NextFloat(.92f, 1.07f));
    }

    // The server already sends a four-second warning projected onto the receiving z-level.
    // Follow that audio rather than reading the shell's target from outside the listener's PVS.
    private void OnWarning(Entity<AudioComponent> ent, ref ComponentInit args)
    {
        // The replicated warning is also used for neurotoxin hallucinations: both must sound alike.
        if (ent.Comp.FileName == "/Audio/_RMC14/Weapons/gun_mortar_travel.ogg" && _incomingShells.Count < 8)
            _incomingShells.Add(ent.Owner);
    }

    private void PlayWarnings()
    {
        // Wait for the audio entity's transform to settle before placing the final rising pass.
        foreach (var uid in _incomingShells)
        {
            if (_timing.CurTime < _nextDive || !TryComp(uid, out AudioComponent? sound))
                continue;

            var age = Math.Max(0, (float) (_timing.CurTime - sound.AudioStart).TotalSeconds);
            var point = _transform.GetMapCoordinates(uid);
            if (age > 3.9f || !Nearby(point, 15, out var distance))
                continue;

            _nextDive = _timing.CurTime + TimeSpan.FromMilliseconds(340);
            var transmission = Math.Min(1f, SharedAudioSystem.VolumeToGain(sound.Params.Volume));
            PlayDetail("dive", _transform.ToCoordinates(point), .44f * transmission * (1 - distance / 16), 15f, 1, age);
        }

        _incomingShells.Clear();
    }

    public void Casing(MapCoordinates point)
    {
        if (_timing.CurTime < _nextCase || !Nearby(point, 5f, out var distance))
            return;

        _nextCase = _timing.CurTime + TimeSpan.FromMilliseconds(115);
        var surface = EntityManager.System<CMUCombatParticleSystem>().Ground(point);
        var clip = surface switch
        {
            CMUImpactSurface.Water => "plink",
            CMUImpactSurface.Metal or CMUImpactSurface.Stone or CMUImpactSurface.Glass => "brass",
            _ => "dull",
        };
        var gain = surface == CMUImpactSurface.Snow ? .044f : .17f;
        PlayDetail(clip, _transform.ToCoordinates(point), gain / (1 + distance), 5f, _random.NextFloat(.88f, 1.13f));
    }

    private void OnHardImpact(ImpactEffectEvent ev)
    {
        if (ev.Surface is not (CMUImpactSurface.Metal or CMUImpactSurface.Armor or CMUImpactSurface.Ricochet) ||
            _timing.CurTime < _nextImpact ||
            !TryGetEntity(ev.Coordinates.NetEntity, out var parent) || Deleted(parent))
            return;

        var point = _transform.ToMapCoordinates(GetCoordinates(ev.Coordinates));
        if (!Nearby(point, 11f, out var distance))
            return;

        _nextImpact = _timing.CurTime + TimeSpan.FromMilliseconds(77);
        var skip = ev.Surface == CMUImpactSurface.Ricochet;
        var gain = skip ? .48f : ev.Surface == CMUImpactSurface.Armor ? .35f : .23f;
        PlayDetail(skip ? "skip" : "plate", _transform.ToCoordinates(point),
            gain / (1 + .24f * distance), 11f, _random.NextFloat(.84f, 1.16f));
    }

    private bool Nearby(MapCoordinates point, float range, out float distance)
    {
        distance = 0;
        if (point.MapId == MapId.Nullspace || !TryComp(_player.LocalEntity, out TransformComponent? xform) ||
            xform.MapID != point.MapId)
            return false;

        distance = Vector2.Distance(_transform.GetWorldPosition(xform), point.Position);
        return distance < range;
    }

    // The point of nearest approach must lie inside this tick's path. Never extrapolate
    // past walls or play the crack for a bullet merely travelling towards the listener.
    internal static bool NearPass(Vector2 relative, Vector2 velocity, float seconds, out Vector2 side)
    {
        side = default;
        var speedSquared = velocity.LengthSquared();
        if (speedSquared < 100f)
            return false;

        var past = Vector2.Dot(relative, velocity) / speedSquared;
        if (past < 0f || past >= seconds)
            return false;

        side = relative - velocity * past;
        return side.LengthSquared() is > .04f and < 4f;
    }

    private void CheckClosePass(float frameTime)
    {
        if (_timing.CurTime < _nextSnap || _player.LocalEntity is not { } user ||
            !TryComp(user, out TransformComponent? player) || player.MapID == MapId.Nullspace)
            return;

        var listener = _transform.GetMapCoordinates(player);
        var rounds = EntityQueryEnumerator<ProjectileComponent, PhysicsComponent, TransformComponent>();
        while (rounds.MoveNext(out var uid, out var projectile, out var body, out var xform))
        {
            if (player.MapID != xform.MapID || projectile.Shooter == user || projectile.ProjectileSpent ||
                projectile.ImpactEffect?.Id != "BulletImpactEffect")
                continue;

            var relative = _transform.GetWorldPosition(xform) - listener.Position;
            if (!NearPass(relative, body.LinearVelocity, frameTime, out var side) || HasComp<FlyBySoundComponent>(uid))
                continue;

            var distance = side.Length();
            if (_audio.GetOcclusion(listener, side, distance) >= .75f)
                continue;

            _nextSnap = _timing.CurTime + TimeSpan.FromMilliseconds(94);
            var origin = new MapCoordinates(listener.Position + side, listener.MapId);
            var gain = (.63f - .25f * distance) * (_space.Enclosed(listener) ? 1.08f : 1f);
            PlayDetail("snap", _transform.ToCoordinates(origin), gain, 5, _random.NextFloat(.9f, 1.11f));
            break;
        }
    }

    private void PlayDetail(string name, EntityCoordinates origin, float gain, float range, float pitch, float offset = 0)
    {
        for (var i = _closeSounds.Count - 1; i >= 0; i--)
        {
            if (!Exists(_closeSounds[i]))
                _closeSounds.RemoveAt(i);
        }

        // Keep two close voices free for the shell approach and the first debris shower.
        if (_closeSounds.Count >= (name is "dive" or "rattle" or "shed" ? 14 : 12))
            return;

        var clip = Sample(name);
        if (!_budget.CanPlayTransient(clip))
            return;

        var parameters = AudioParams.Default.WithMaxDistance(range).WithRolloffFactor(0).WithPlayOffset(offset)
            .WithPitchScale(pitch).WithVolume(SharedAudioSystem.GainToVolume(gain));
        if (_audio.PlayStatic(clip, Filter.Local(), origin, false, parameters) is { } played)
            _closeSounds.Add(played.Entity);
    }
}
