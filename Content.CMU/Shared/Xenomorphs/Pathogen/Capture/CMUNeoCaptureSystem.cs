using Content.Shared._RMC14.Marines;
using Content.Shared._RMC14.Pulling;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Capture;

public sealed partial class CMUNeoCaptureSystem : EntitySystem
{
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private MovementSpeedModifierSystem _movement = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly TimeSpan ResetDelay = TimeSpan.FromSeconds(1);

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUNeoCaptureComponent, PullStartedMessage>(OnGrab);
        SubscribeLocalEvent<CMUNeoCaptureComponent, PullStoppedMessage>(OnRelease);
        SubscribeLocalEvent<CMUNeoCaptureComponent, PullSlowdownAttemptEvent>(OnPullSpeed);
        SubscribeLocalEvent<CMUCaptureStruggleComponent, MobStateChangedEvent>(OnMobStateChanged);
    }

    private void OnGrab(Entity<CMUNeoCaptureComponent> neo, ref PullStartedMessage args)
    {
        var marine = args.PulledUid;
        if (_net.IsClient || neo.Owner != args.PullerUid || !HasComp<MarineComponent>(marine)
            || !_mobState.IsAlive(marine) || _hive.FromSameHive(neo.Owner, marine))
            return;

        var now = _timing.CurTime;
        var fresh = !TryComp<CMUCaptureStruggleComponent>(marine, out var struggle);
        struggle ??= EnsureComp<CMUCaptureStruggleComponent>(marine);
        if (fresh || struggle.ResetAt <= now)
        {
            struggle.Remaining = 1;
            _popup.PopupEntity(Loc.GetString("cmu-neo-capture-struggle", ("marine", marine), ("neo", neo.Owner)),
                marine, PopupType.MediumCaution);
        }

        struggle.ResetAt = null;
        struggle.Holder = neo.Owner;
        struggle.EndsAt = struggle.Remaining > 0 ? now + neo.Comp.StruggleDuration * struggle.Remaining : null;
        Dirty(marine, struggle);
        _movement.RefreshMovementSpeedModifiers(neo.Owner);
    }

    private void OnRelease(Entity<CMUNeoCaptureComponent> neo, ref PullStoppedMessage args)
    {
        if (_net.IsClient || neo.Owner != args.PullerUid
            || !TryComp<CMUCaptureStruggleComponent>(args.PulledUid, out var struggle) || struggle.Holder != neo.Owner)
            return;

        var now = _timing.CurTime;
        struggle.Remaining = struggle.EndsAt is { } end && end > now ? (end - now) / neo.Comp.StruggleDuration : 0;
        struggle.Holder = null;
        struggle.EndsAt = null;
        struggle.ResetAt = now + ResetDelay;
        Dirty(args.PulledUid, struggle);
    }

    private void OnPullSpeed(Entity<CMUNeoCaptureComponent> neo, ref PullSlowdownAttemptEvent args)
    {
        if (TryComp<CMUCaptureStruggleComponent>(args.Target, out var struggle)
            && struggle.Holder == neo.Owner && struggle.EndsAt > _timing.CurTime)
            args.OverrideMultiplier = neo.Comp.StruggleSpeed;
    }

    private void OnMobStateChanged(Entity<CMUCaptureStruggleComponent> marine, ref MobStateChangedEvent args)
    {
        if (_net.IsClient || args.NewMobState == MobState.Alive)
            return;

        var holder = marine.Comp.Holder;
        RemComp<CMUCaptureStruggleComponent>(marine);
        if (holder is { } neo)
            _movement.RefreshMovementSpeedModifiers(neo);
    }

    public override void Update(float frameTime)
    {
        if (_net.IsClient)
            return;

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUCaptureStruggleComponent>();
        while (query.MoveNext(out var uid, out var struggle))
        {
            if (struggle.ResetAt <= now)
            {
                RemComp<CMUCaptureStruggleComponent>(uid);
                continue;
            }

            if (struggle.EndsAt <= now && struggle.Holder is { } neo)
            {
                struggle.EndsAt = null;
                struggle.Remaining = 0;
                Dirty(uid, struggle);
                _movement.RefreshMovementSpeedModifiers(neo);
            }
        }
    }
}
