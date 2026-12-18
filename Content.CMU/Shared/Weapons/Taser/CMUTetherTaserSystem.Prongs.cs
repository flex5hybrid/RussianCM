using Content.Shared.Body.Part;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Medical.Anatomy.BodyParts;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.CMU14.Medical.Injuries.Trauma;
using Content.Shared.Damage;
using Content.Shared.CMU14.Medical.Injuries.Pain;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.FixedPoint;
using Content.Shared.IdentityManagement;
using Content.Shared.Movement.Events;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Standing;
using Content.Shared.Verbs;
using Robust.Shared.Player;

namespace Content.Shared.CMU14.Weapons.Taser;

/// <summary>
/// The prongs a taser probe leaves behind: they hurt to walk on, and only come out when pulled.
/// See <see cref="CMUTaserProngsComponent"/>.
/// </summary>
public sealed partial class CMUTetherTaserSystem
{
    [Dependency] private CMUMedicalBodyIndexSystem _medicalIndex = default!;
    [Dependency] private SharedPainShockSystem _pain = default!;
    [Dependency] private SharedBodyPartHealthSystem _partHealth = default!;
    [Dependency] private StandingStateSystem _standing = default!;

    private static readonly DamageImpact ProngRemovalImpact =
        new(DamageImpactDelivery.Contact, DamageImpactContact.Fragment, DamageImpactPenetration.Low, DamageImpactEnergy.Low);

    private void InitializeProngs()
    {
        SubscribeLocalEvent<CMUTaserProngsComponent, GetVerbsEvent<AlternativeVerb>>(OnProngsVerbs);
        SubscribeLocalEvent<CMUTaserProngsComponent, CMUTaserProbePullOutDoAfterEvent>(OnPullOut);
        SubscribeLocalEvent<CMUTaserProngsComponent, MoveInputEvent>(OnProngsMoveInput);
        SubscribeLocalEvent<CMUTaserProngsComponent, MoveEvent>(OnProngsMove);
        SubscribeLocalEvent<CMUTaserProngsComponent, ExaminedEvent>(OnProngsExamined);
    }

    private void AddProngs(EntityUid target)
    {
        var prongs = EnsureComp<CMUTaserProngsComponent>(target);
        prongs.Count = Math.Min(prongs.Count + 1, prongs.MaxCount);

        // The hit has its own popup; hold this one back so the two don't stack.
        var now = _timing.CurTime;
        if (prongs.NextFeel < now + TimeSpan.FromSeconds(5))
            prongs.NextFeel = now + TimeSpan.FromSeconds(5);

        Dirty(target, prongs);
    }

    private void OnProngsVerbs(Entity<CMUTaserProngsComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || ent.Comp.Count <= 0)
            return;

        var user = args.User;
        var target = ent.Owner;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("cmu-taser-verb-pull-out"),
            Act = () =>
            {
                var doAfter = new DoAfterArgs(EntityManager, user, ent.Comp.RemoveDelay, new CMUTaserProbePullOutDoAfterEvent(), target, target)
                {
                    BreakOnMove = true,
                    NeedHand = true,
                };

                _doAfter.TryStartDoAfter(doAfter);
            },
        });
    }

    private void OnPullOut(Entity<CMUTaserProngsComponent> ent, ref CMUTaserProbePullOutDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled)
            return;

        args.Handled = true;
        if (_net.IsClient)
            return;

        // Any wire still on them goes with the prongs.
        if (TryComp(ent, out CMUTaserTetheredComponent? tethered))
        {
            foreach (var gun in new List<EntityUid>(tethered.Tasers))
            {
                if (TryComp(gun, out CMUTetherTaserComponent? taser))
                    Detach((gun, taser), null, null);
            }

            // Detaching the last taser already removes this; only stale entries are left to clear.
            if (tethered.Tasers.Count > 0)
                RemCompDeferred<CMUTaserTetheredComponent>(ent);
        }

        _pain.AddPainPulse(ent, (FixedPoint2) (ent.Comp.RemovePainPerProbe * ent.Comp.Count));
        WoundOnRemoval(ent, args.User);
        RemCompDeferred<CMUTaserProngsComponent>(ent);

        var user = args.User;
        var target = ent.Owner;
        if (user == target)
        {
            _popup.PopupEntity(Loc.GetString("cmu-taser-prongs-removed-self"), target, target, PopupType.Medium);
            _popup.PopupEntity(Loc.GetString("cmu-taser-prongs-removed-self-others", ("user", Identity.Entity(user, EntityManager))),
                target, Filter.PvsExcept(target), true, PopupType.Medium);
        }
        else
        {
            _popup.PopupEntity(Loc.GetString("cmu-taser-prongs-removed-target", ("user", Identity.Entity(user, EntityManager))),
                target, target, PopupType.Medium);
            _popup.PopupEntity(Loc.GetString("cmu-taser-prongs-removed-others",
                    ("user", Identity.Entity(user, EntityManager)), ("target", Identity.Entity(target, EntityManager))),
                target, Filter.PvsExcept(target), true, PopupType.Medium);
        }
    }

    /// <summary>The barbs tear a little on the way out: a very minor piercing wound on the torso.</summary>
    private void WoundOnRemoval(Entity<CMUTaserProngsComponent> ent, EntityUid user)
    {
        var amount = FixedPoint2.New(ent.Comp.RemoveDamagePerProbe * ent.Comp.Count);
        if (amount <= FixedPoint2.Zero)
            return;

        var damage = new DamageSpecifier();
        damage.DamageDict["Piercing"] = amount;

        foreach (var (part, partComp) in _medicalIndex.GetBodyParts(ent))
        {
            if (partComp.PartType != BodyPartType.Torso)
                continue;

            if (_partHealth.TryApplyPartDamage(ent, part, damage,
                    tool: user, mechanism: CMUTraumaMechanism.Pierce, origin: user, impact: ProngRemovalImpact))
            {
                return;
            }

            break;
        }

        // No body-part medical (or it's off): plain damage instead.
        _damageable.TryChangeDamage(ent.Owner, damage, interruptsDoAfters: false, origin: user);
    }

    // The popup only when they set off, not every step or turn, and at most once per FeelCooldown.
    private void OnProngsMoveInput(Entity<CMUTaserProngsComponent> ent, ref MoveInputEvent args)
    {
        if (_net.IsClient ||
            !args.HasDirectionalMovement ||
            (args.OldMovement & MoveButtons.AnyDirection) != MoveButtons.None)
        {
            return;
        }

        var now = _timing.CurTime;
        if (now < ent.Comp.NextFeel || !_mobState.IsAlive(ent))
            return;

        ent.Comp.NextFeel = now + ent.Comp.FeelCooldown;
        _popup.PopupEntity(Loc.GetString("cmu-taser-prongs-feel"), ent, ent, PopupType.SmallCaution);
    }

    // Like shrapnel: a pulse of pain every few steps walked.
    private void OnProngsMove(Entity<CMUTaserProngsComponent> ent, ref MoveEvent args)
    {
        if (_net.IsClient || _timing.ApplyingState)
            return;
        if (args.ParentChanged || args.OldPosition == args.NewPosition)
            return;
        if (!args.NewPosition.TryDistance(EntityManager, _transform, args.OldPosition, out var distance) || distance <= 0.05f)
            return;

        ent.Comp.Walked += distance;
        if (ent.Comp.Walked < ent.Comp.PainDistance)
            return;

        ent.Comp.Walked %= ent.Comp.PainDistance;

        var now = _timing.CurTime;
        if (now < ent.Comp.NextPain)
            return;

        if (!_mobState.IsAlive(ent) ||
            _standing.IsDown(ent) ||
            (TryComp(ent, out BuckleComponent? buckle) && buckle.Buckled))
        {
            return;
        }

        ent.Comp.NextPain = now + ent.Comp.PainCooldown;
        _pain.AddPainPulse(ent, (FixedPoint2) (ent.Comp.PainPerProbe * ent.Comp.Count));
        _pain.OnRecomputeTrigger(ent);
    }

    private void OnProngsExamined(Entity<CMUTaserProngsComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.Count <= 0)
            return;

        args.PushMarkup(Loc.GetString("cmu-taser-prongs-examine", ("target", Identity.Entity(ent, EntityManager))));
    }
}
