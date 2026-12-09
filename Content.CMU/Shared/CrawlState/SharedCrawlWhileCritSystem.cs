using Content.Shared.ActionBlocker;
using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Xenonids.Construction.Nest;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Medical.Bloodloss;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Stunnable;
using Robust.Shared.Containers;
using Robust.Shared.Network;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.CrawlState;

public sealed partial class SharedCrawlWhileCritSystem : EntitySystem
{
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private MobThresholdSystem _thresholds = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedContainerSystem _container = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CrawlWhileCritComponent, MobStateChangedEvent>(OnMobStateChanged);

        SubscribeLocalEvent<ActiveCrawlWhileCritComponent, UpdateCanMoveEvent>(OnUpdateCanMove,
            after: new[] { typeof(MobStateSystem) });
        SubscribeLocalEvent<ActiveCrawlWhileCritComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    private void OnMobStateChanged(Entity<CrawlWhileCritComponent> ent, ref MobStateChangedEvent args)
    {
        if (_timing.ApplyingState)
            return;

        if (args.NewMobState == MobState.Critical)
        {
            if (CanCrawl(ent))
                TryBeginCrawl(ent);
            else
                ShowServerPopup(ent, "cmu-crawl-crit-past-window", PopupType.SmallCaution);
            return;
        }

        StopCrawl(ent.Owner);
    }

    /// <summary>Starts crawling for a mob that just passed out from blood loss, whatever their damage.</summary>
    public void TryStartBloodlossCrawl(EntityUid uid)
    {
        if (!TryComp<CrawlWhileCritComponent>(uid, out var crawl) ||
            !TryComp<MobStateComponent>(uid, out var state) ||
            state.CurrentState != MobState.Critical)
        {
            return;
        }

        TryBeginCrawl((uid, crawl));
    }

    private bool CanCrawl(Entity<CrawlWhileCritComponent> ent)
    {
        return HasComp<CMUBloodlossUnconsciousComponent>(ent) || IsWithinCrawlWindow(ent);
    }

    /// <summary>
    /// Crawling is allowed while total damage is below the cutoff between the crit and dead thresholds
    /// (halfway by default). Getting hit doesn't stop the crawl; only reaching this cutoff does.
    /// </summary>
    private bool IsWithinCrawlWindow(Entity<CrawlWhileCritComponent> ent)
    {
        if (!TryComp<DamageableComponent>(ent, out var damageable))
            return false;

        if (!_thresholds.TryGetThresholdForState(ent, MobState.Critical, out var critThreshold) ||
            !_thresholds.TryGetThresholdForState(ent, MobState.Dead, out var deadThreshold))
        {
            return false;
        }

        var cutoff = critThreshold.Value + (deadThreshold.Value - critThreshold.Value) * ent.Comp.CrawlCutoffFraction;
        return _damageable.GetTotalDamage((ent, damageable)) < cutoff;
    }

    private void TryBeginCrawl(Entity<CrawlWhileCritComponent> ent)
    {
        if (HasComp<ActiveCrawlWhileCritComponent>(ent))
            return;

        var active = EnsureComp<ActiveCrawlWhileCritComponent>(ent);
        active.StartAt = _timing.CurTime + ent.Comp.ActivationDelay;
        active.Started = false;
        Dirty(ent.Owner, active);
    }

    private void StopCrawl(EntityUid ent)
    {
        if (!HasComp<ActiveCrawlWhileCritComponent>(ent))
            return;

        // Refresh AFTER removal so our ActiveCrawlWhileCritComponent handlers don't keep the mob crawling.
        RemComp<ActiveCrawlWhileCritComponent>(ent);
        _blocker.UpdateCanMove(ent);
        _speed.RefreshMovementSpeedModifiers(ent);
    }

    private void OnUpdateCanMove(Entity<ActiveCrawlWhileCritComponent> ent, ref UpdateCanMoveEvent args)
    {
        if (!ent.Comp.Started)
            return;

        if (!TryComp<MobStateComponent>(ent, out var state) || state.CurrentState != MobState.Critical)
            return;

        if (TryComp<BuckleComponent>(ent, out var buckle) && buckle.Buckled)
            return;

        if (HasComp<XenoNestedComponent>(ent))
            return;

        if (IsCrawlBlocked(ent))
            return;

        args.Uncancel();
    }

    private void OnRefreshSpeed(Entity<ActiveCrawlWhileCritComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (!ent.Comp.Started)
            return;

        if (!TryComp<CrawlWhileCritComponent>(ent, out var crawl))
            return;

        if (IsCrawlBlocked(ent))
            return;

        args.ModifySpeed(crawl.WalkSpeedModifier, crawl.SprintSpeedModifier);
    }

    private bool IsCrawlBlocked(EntityUid ent)
    {
        return HasComp<StunnedComponent>(ent) ||
               HasComp<KnockedDownComponent>(ent) ||
               HasComp<RMCUnconsciousComponent>(ent);
    }

    private void ShowServerPopup(EntityUid target, string locKey, PopupType type)
    {
        if (_net.IsClient)
            return;

        _popup.PopupEntity(Loc.GetString(locKey), target, target, type);
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<ActiveCrawlWhileCritComponent, CrawlWhileCritComponent>();
        while (query.MoveNext(out var uid, out var active, out var crawl))
        {
            if (!CanCrawl((uid, crawl)))
            {
                if (active.Started)
                    ShowServerPopup(uid, "cmu-crawl-crit-too-hurt", PopupType.SmallCaution);

                StopCrawl(uid);
                continue;
            }

            if (active.Started)
                continue;

            if (now < active.StartAt)
                continue;

            active.Started = true;
            Dirty(uid, active);

            _blocker.UpdateCanMove(uid);
            _speed.RefreshMovementSpeedModifiers(uid);

            ShowServerPopup(uid, GetActivationPopupKey(uid), PopupType.Small);
        }
    }

    private string GetActivationPopupKey(EntityUid ent)
    {
        if (HasComp<XenoNestedComponent>(ent))
            return "cmu-crawl-crit-nested";

        if (TryComp<BuckleComponent>(ent, out var buckle) && buckle.Buckled)
            return "cmu-crawl-crit-restrained";

        if (_container.IsEntityInContainer(ent))
            return "cmu-crawl-crit-in-container";

        return "cmu-crawl-crit-started";
    }
}
