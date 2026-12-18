using Content.Shared._RMC14.Fireman;
using Content.Shared._RMC14.Weapons.Melee;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>Grip, disarm and body-dropping behaviour for the hostile Working Joe's fistfights.</summary>
public sealed partial class CMUHostileWorkingJoeSystem
{
    [Dependency] private FiremanCarrySystem _fireman = default!;

    /// <summary>
    ///     Set while the Joe starts a pull. RMC probes every pull with a light attack (barricade check), and swapping
    ///     that probe for a disarm would make RMC cancel the pull.
    /// </summary>
    private bool _grabbing;

    private bool TryGrab(EntityUid joe, EntityUid target)
    {
        _grabbing = true;
        try
        {
            return _pulling.TryStartPull(joe, target);
        }
        finally
        {
            _grabbing = false;
        }
    }

    /// <summary>
    ///     When the Joe is already pulling <paramref name="target"/>, occasionally tightens that pull into an
    ///     aggressive grip. True if the Joe holds the target, so no fresh grab should be attempted.
    /// </summary>
    private bool TryTightenGrip(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid target, TimeSpan now)
    {
        if (!TryComp(ent, out PullerComponent? puller) || puller.Pulling != target)
            return false;

        if (!TryComp(ent, out CanFiremanCarryComponent? carry)
            || carry.AggressiveGrab
            || now - ent.Comp.PullStartedAt < ent.Comp.AggressiveGripDelay
            || !_random.Prob(ent.Comp.AggressiveGripChance))
        {
            return true;
        }

        _fireman.TryAggressiveGrab((ent.Owner, carry!), target);
        return true;
    }

    /// <summary>The Joe lets go of whoever it was dragging once they're dead.</summary>
    private void DropDeadBody(EntityUid joe)
    {
        if (!TryComp(joe, out PullerComponent? puller)
            || puller.Pulling is not { } pulled
            || !_mobQuery.TryComp(pulled, out var state)
            || !_mobState.IsDead(pulled, state)
            || !TryComp(pulled, out PullableComponent? pullable))
        {
            return;
        }

        _pulling.TryStopPull(pulled, pullable, joe);
    }

    /// <summary>
    ///     Sometimes turns the punch the Joe is throwing at a human into a disarm. Done on the attack itself so it
    ///     catches every swing, whichever system started it.
    /// </summary>
    private void OnMeleeAttackAttempt(Entity<CMUHostileWorkingJoeComponent> ent, ref MeleeAttackAttemptEvent args)
    {
        if (_grabbing
            || args.Attack is not LightAttackEvent light
            || light.Target is not { } netTarget
            || !TryGetEntity(netTarget, out var target)
            || !ValidLivingMob(target.Value)
            || !IsHuman(target.Value)
            || !_random.Prob(ent.Comp.DisarmChance))
        {
            return;
        }

        args.Attack = new DisarmAttackEvent(netTarget, light.Coordinates);
    }
}
