// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Content.Shared.CMU14.OrbitalCannon;
using Content.Shared.CMU14.Sprite;
using Robust.Shared.Map;

// ReSharper disable CheckNamespace
namespace Content.Shared._RMC14.OrbitalCannon;

/// <summary>Falling warheads and cluster submunitions, landing on the beat of the bombardment.</summary>
public sealed partial class OrbitalCannonSystem
{
    [Dependency] private CMUSpriteDescentSystem _spriteDescent = default!;

    private void CMUSpawnWarheadFall(EntityUid uid, OrbitalCannonExplosionComponent explosion)
    {
        if (explosion.FallEffect is { } fallEffect)
            SpawnAtPosition(fallEffect, _transform.GetMoverCoordinates(uid));
    }

    private void CMUDetonateLandedSubmunitions(EntityUid uid, OrbitalCannonExplosionComponent explosion, TimeSpan time)
    {
        for (var i = 0; i < explosion.Pending.Count; i++)
        {
            var impact = explosion.Pending[i];
            if (time < impact.At)
                continue;

            explosion.Pending.RemoveAt(i);
            i--;
            CMUFireOrbitalExplosionStep(uid, explosion.MultiZ, impact.Step, impact.MapCoordinates);
        }
    }

    /// <summary>Steps with falling submunitions run their fall's length early, so the impact lands on time.</summary>
    private TimeSpan CMUStepTime(OrbitalCannonExplosion step, TimeSpan time)
    {
        return step.SubmunitionFallEffect is { } fall
            ? time + _spriteDescent.GetDuration(fall)
            : time;
    }

    private bool CMUQueueSubmunitionFall(OrbitalCannonExplosionComponent explosion, OrbitalCannonExplosion step, TimeSpan landAt, MapCoordinates mapCoordinates)
    {
        if (step.SubmunitionFallEffect is not { } fallEffect)
            return false;

        Spawn(fallEffect, mapCoordinates);
        explosion.Pending.Add(new OrbitalCannonPendingImpact(landAt, step, mapCoordinates, _transform.ToCoordinates(mapCoordinates)));
        return true;
    }
}
