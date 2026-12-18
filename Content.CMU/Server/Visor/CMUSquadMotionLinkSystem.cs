using Content.Shared._RMC14.Inventory;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.MotionDetector;
using Content.Shared.CMU14.Visor;
using Microsoft.Extensions.ObjectPool;
using Robust.Shared.Map;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server.CMU14.Visor;

/// <summary>
/// Links a squad optic to the motion trackers of nearby members of its wearer's squad, so its wearer sees what they pick up.
/// </summary>
public sealed partial class CMUSquadMotionLinkSystem : EntitySystem
{
    [Dependency] private SharedCMInventorySystem _rmcInventory = default!;
    [Dependency] private SquadSystem _squad = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(0.25);

    private readonly record struct TrackerScan(EntityUid Carrier, MapCoordinates Position, MotionDetectorComponent Detector);

    private readonly Dictionary<(EntityUid Squad, MapId Map), List<TrackerScan>> _scans = new();
    private readonly ObjectPool<List<TrackerScan>> _scanLists =
        new DefaultObjectPool<List<TrackerScan>>(new ListPolicy<TrackerScan>());
    private readonly List<MotionDetectorComponent> _inRange = new();
    private TimeSpan _nextUpdate;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;

        _inRange.Clear();
        foreach (var scans in _scans.Values)
            _scanLists.Return(scans);
        _scans.Clear();

        var stale = EntityQueryEnumerator<CMUSquadMotionLinkComponent>();
        while (stale.MoveNext(out var uid, out _))
        {
            if (!HasComp<CMUSquadVisorWearerComponent>(uid))
                RemCompDeferred<CMUSquadMotionLinkComponent>(uid);
        }

        var indexed = false;
        var wearers = EntityQueryEnumerator<CMUSquadVisorWearerComponent>();
        while (wearers.MoveNext(out var wearer, out var marker))
        {
            if (!marker.MotionLinkEnabled)
                continue;

            var link = EnsureComp<CMUSquadMotionLinkComponent>(wearer);
            if (!_squad.TryGetMemberSquad(wearer, out var squad))
                continue;

            if (!indexed)
            {
                IndexTrackers(now);
                indexed = true;
            }

            var position = _transform.GetMapCoordinates(wearer);
            if (!_scans.TryGetValue((squad.Owner, position.MapId), out var scans))
                continue;

            var latest = TimeSpan.Zero;
            _inRange.Clear();
            foreach (var scan in scans)
            {
                if (scan.Carrier == wearer || !scan.Position.InRange(position, link.Range))
                    continue;

                _inRange.Add(scan.Detector);
                if (scan.Detector.LastScan > latest)
                    latest = scan.Detector.LastScan;
            }

            // Keep the last picture until a linked tracker has a newer scan.
            if (_inRange.Count == 0 || latest <= link.LastScan)
                continue;

            link.Blips.Clear();
            foreach (var detector in _inRange)
                link.Blips.AddRange(detector.Blips);

            link.LastScan = latest;
            Dirty(wearer, link);
        }
    }

    private void IndexTrackers(TimeSpan now)
    {
        var detectors = EntityQueryEnumerator<MotionDetectorComponent>();
        while (detectors.MoveNext(out var uid, out var detector))
        {
            if (now > detector.LastScan + detector.ScanDuration ||
                !_rmcInventory.TryGetUserHoldingOrStoringItem(uid, out var carrier) ||
                !_squad.TryGetMemberSquad(carrier, out var squad))
            {
                continue;
            }

            var position = _transform.GetMapCoordinates(carrier);
            var key = (squad.Owner, position.MapId);
            if (!_scans.TryGetValue(key, out var scans))
            {
                scans = _scanLists.Get();
                _scans.Add(key, scans);
            }

            scans.Add(new TrackerScan(carrier, position, detector));
        }
    }
}
