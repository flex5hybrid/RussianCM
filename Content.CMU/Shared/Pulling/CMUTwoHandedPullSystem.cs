using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Mobs.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Events;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Pulling;

public sealed partial class CMUTwoHandedPullSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedVirtualItemSystem _virtual = default!;

    public override void Initialize()
    {
        // PullingSystem puts the first virtual item in hand on its HandsComponent subscription.
        SubscribeLocalEvent<CMUTwoHandedPullComponent, PullStartedMessage>(OnPullStarted, after: [typeof(PullingSystem)]);
        SubscribeLocalEvent<CMUTwoHandedPullComponent, PullStoppedMessage>(OnPullStopped, after: [typeof(PullingSystem)]);
        SubscribeLocalEvent<CMUTwoHandedPullComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<CMUTwoHandedPullComponent, AfterAutoHandleStateEvent>(OnAfterState);
    }

    public bool IsTwoHanded(EntityUid puller)
    {
        return TryComp(puller, out CMUTwoHandedPullComponent? comp) && comp.Active;
    }

    private void OnPullStarted(Entity<CMUTwoHandedPullComponent> ent, ref PullStartedMessage args)
    {
        if (args.PullerUid != ent.Owner || _timing.ApplyingState)
            return;

        if (!TryComp(ent, out PullerComponent? puller) || !puller.NeedsHands)
            return;

        if (!HasComp<MobStateComponent>(args.PulledUid))
            return;

        // The first hand already holds the pull; the second has to be free too.
        if (!_hands.TryGetEmptyHand(ent.Owner, out _) ||
            !_virtual.TrySpawnVirtualItemInHand(args.PulledUid, ent.Owner))
        {
            return;
        }

        SetActive(ent, true);
        _popup.PopupClient(
            Loc.GetString("cmu-pull-two-handed-start", ("target", Identity.Entity(args.PulledUid, EntityManager))),
            ent.Owner,
            ent.Owner);
    }

    private void OnPullStopped(Entity<CMUTwoHandedPullComponent> ent, ref PullStoppedMessage args)
    {
        if (args.PullerUid != ent.Owner || _timing.ApplyingState)
            return;

        SetActive(ent, false);

        // PullingSystem only clears one hand; take the other grip away too.
        _virtual.DeleteInHandsMatching(ent.Owner, args.PulledUid);
    }

    private void OnRefreshSpeed(Entity<CMUTwoHandedPullComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (!ent.Comp.Active || !TryComp(ent, out PullerComponent? puller) || puller.Pulling == null)
            return;

        args.ModifySpeed(ent.Comp.WalkSpeedModifier, ent.Comp.SprintSpeedModifier);
    }

    private void OnAfterState(Entity<CMUTwoHandedPullComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    /// <summary>
    /// Called by <see cref="PullingSystem"/> when a pull virtual item is going away.
    /// Returns true if another hand still grips the target, so the pull should continue one-handed.
    /// </summary>
    public bool TryKeepPullAfterGripReleased(EntityUid puller, EntityUid pulled, EntityUid? releasedItem)
    {
        if (!TryComp(puller, out CMUTwoHandedPullComponent? comp))
            return false;

        var remaining = 0;
        foreach (var held in _hands.EnumerateHeld(puller))
        {
            if (held == releasedItem ||
                EntityManager.IsQueuedForDeletion(held) ||
                !TryComp(held, out VirtualItemComponent? virt) ||
                virt.BlockingEntity != pulled)
            {
                continue;
            }

            remaining++;
        }

        if (remaining >= 2)
            return true;

        if (comp.Active)
        {
            SetActive((puller, comp), false);
            if (remaining > 0)
                _popup.PopupClient(Loc.GetString("cmu-pull-two-handed-release"), puller, puller);
        }

        return remaining > 0;
    }

    private void SetActive(Entity<CMUTwoHandedPullComponent> ent, bool active)
    {
        if (ent.Comp.Active == active)
            return;

        ent.Comp.Active = active;
        Dirty(ent);
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }
}
