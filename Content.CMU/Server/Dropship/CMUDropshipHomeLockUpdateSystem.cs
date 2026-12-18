using Content.Shared.CMU14.Dropship;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Dropship;

/// <summary>Locks each <see cref="CMUDropshipHomeLockComponent"/> console while its dropship is away from a home pad.</summary>
public sealed partial class CMUDropshipHomeLockUpdateSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(1);
    private TimeSpan _nextCheck;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + CheckInterval;

        var consoles = EntityQueryEnumerator<CMUDropshipHomeLockComponent, TransformComponent>();
        while (consoles.MoveNext(out var uid, out var lockComp, out var xform))
        {
            var locked = !IsHome(xform);
            if (locked == lockComp.Locked)
                continue;

            lockComp.Locked = locked;
            Dirty(uid, lockComp);
            if (locked)
                _ui.CloseUis(uid);
        }
    }

    /// <summary>The console's dropship sits on the same map as a recall-only home pad.</summary>
    private bool IsHome(TransformComponent console)
    {
        if (console.GridUid is not { } grid || Transform(grid).MapUid is not { } map)
            return false;

        var pads = EntityQueryEnumerator<CMUDropshipRecallOnlyDestinationComponent, TransformComponent>();
        while (pads.MoveNext(out _, out _, out var padXform))
        {
            if (padXform.MapUid == map)
                return true;
        }

        return false;
    }
}
