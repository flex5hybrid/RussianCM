using Content.Server.Ghost.Roles.Components;
using Content.Server.Mind;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Marines.HyperSleep;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Shuttles.Components;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
/// Clears out pod-spawned ghost roles nobody took (<see cref="CMUUnclaimedPodDespawnComponent"/>): once their time is up
/// or their ship's dropship has left, a body still asleep in its pod with no player is deleted. A body someone has
/// taken, or that has left its pod, is no longer watched. A raffle in progress holds the despawn until it's decided.
/// </summary>
public sealed partial class CMUUnclaimedPodDespawnSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);
    private TimeSpan _nextCheck;

    /// <summary>Starts watching a body that has just been put in a pod.</summary>
    public void Track(EntityUid body, TimeSpan delay)
    {
        var comp = EnsureComp<CMUUnclaimedPodDespawnComponent>(body);
        comp.DespawnAt = _timing.CurTime + delay;
        comp.Dropships.Clear();

        if (Transform(body).MapUid is not { } bodyMap)
            return;

        var dropships = EntityQueryEnumerator<DropshipComponent, TransformComponent>();
        while (dropships.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid is { } map && !HasComp<FTLComponent>(uid) && _zLevels.IsSameZNetwork(map, bodyMap))
                comp.Dropships[uid] = map;
        }
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextCheck)
            return;

        _nextCheck = now + CheckInterval;

        var doomed = new List<EntityUid>();
        var stopWatching = new List<EntityUid>();
        var query = EntityQueryEnumerator<CMUUnclaimedPodDespawnComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (_mind.TryGetMind(uid, out _, out _) || !InPod(uid))
            {
                stopWatching.Add(uid);
                continue;
            }

            if (now < comp.DespawnAt && !DropshipLeft(comp))
                continue;

            // players signed up for it and the draw is still running: let it finish first
            if (TryComp<GhostRoleRaffleComponent>(uid, out var raffle) && raffle.CurrentMembers.Count > 0)
                continue;

            doomed.Add(uid);
        }

        foreach (var uid in stopWatching)
        {
            RemCompDeferred<CMUUnclaimedPodDespawnComponent>(uid);
        }

        foreach (var uid in doomed)
        {
            Log.Info($"Despawning unclaimed pod ghost role {ToPrettyString(uid)}.");
            QueueDel(uid);
        }
    }

    private bool InPod(EntityUid body)
    {
        return _container.TryGetContainingContainer((body, null, null), out var container) &&
               HasComp<HyperSleepChamberComponent>(container.Owner);
    }

    /// <summary>Whether a dropship docked at spawn is now in flight or somewhere else.</summary>
    private bool DropshipLeft(CMUUnclaimedPodDespawnComponent comp)
    {
        foreach (var (dropship, map) in comp.Dropships)
        {
            if (TerminatingOrDeleted(dropship))
                continue;

            if (HasComp<FTLComponent>(dropship) || Transform(dropship).MapUid != map)
                return true;
        }

        return false;
    }
}
