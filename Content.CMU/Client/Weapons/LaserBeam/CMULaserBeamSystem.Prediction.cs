using Content.Shared.CMU14.Weapons.LaserBeam;

namespace Content.Client.CMU14.Weapons.LaserBeam;

/// <summary>
/// Matches the server's copy of the local player's laser shots against the beams the client already drew.
/// A beam the server agrees with is kept; one it disagrees with is removed and redrawn the way the server fired it.
/// Ported from Starlight's hitscan prediction (https://github.com/ss14Starlight/space-station-14).
/// </summary>
public sealed partial class CMULaserBeamSystem
{
    /// <summary>How long a drawn beam waits for the server's copy before it's forgotten.</summary>
    private static readonly TimeSpan PredictionTimeout = TimeSpan.FromSeconds(2);

    /// <summary>The most the server's beam may turn away from ours, in degrees, and still count as the same shot.</summary>
    private const double MispredictAngle = 2.0;

    /// <summary>The most the server's beam may be longer or shorter than ours, in tiles.</summary>
    private const float MispredictDistance = 0.75f;

    private readonly List<PredictedBeam> _pending = new();

    /// <summary>The predicted beam whose pieces are being spawned right now, if any.</summary>
    private PredictedBeam? _recording;

    private sealed class PredictedBeam(CMULaserBeamVisuals beam, TimeSpan expires)
    {
        public readonly CMULaserBeamVisuals Beam = beam;
        public readonly TimeSpan Expires = expires;
        public readonly List<EntityUid> Entities = new();
        public bool Cancelled;
    }

    /// <summary>
    /// Checks the server's beam for one of our shots against what we drew.
    /// True when ours matched and stays. False when there's nothing to compare against, or when ours was wrong:
    /// then it's removed and returned in <paramref name="replaced"/>, and the server's beam should be drawn instead.
    /// </summary>
    private bool TryConfirmPrediction(CMULaserBeamVisuals server, out PredictedBeam? replaced)
    {
        replaced = null;

        var now = _timing.RealTime;
        _pending.RemoveAll(pending => pending.Expires < now);
        if (_pending.Count == 0)
            return false;

        // Shots the server refused never get a reply, so match by shape rather than strictly in order,
        // and drop anything older than the match.
        var index = _pending.FindIndex(pending => Matches(pending.Beam, server));
        if (index >= 0)
        {
            _pending.RemoveRange(0, index + 1);
            return true;
        }

        replaced = _pending[0];
        _pending.RemoveAt(0);
        Cancel(replaced);
        return false;
    }

    private static bool Matches(CMULaserBeamVisuals predicted, CMULaserBeamVisuals server)
    {
        var angle = Math.Abs(Angle.ShortestDistance(predicted.Angle, server.Angle).Degrees);
        return angle <= MispredictAngle &&
               MathF.Abs(predicted.Distance - server.Distance) <= MispredictDistance &&
               predicted.HitSolid == server.HitSolid;
    }

    private void Cancel(PredictedBeam beam)
    {
        beam.Cancelled = true;
        foreach (var ent in beam.Entities)
        {
            if (!TerminatingOrDeleted(ent))
                QueueDel(ent);
        }

        beam.Entities.Clear();
    }
}
