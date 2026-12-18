using System.Linq;
using Content.Shared.CMU14.Hearing;
using Content.Shared.Movement.Components;
using Content.Shared.Standing;
using Content.Shared.Popups;
using Robust.Shared.Configuration;
using Robust.Shared.Physics.Components;

namespace Content.Shared.DoAfter;

public abstract partial class SharedDoAfterSystem
{
    [Dependency] private StandingStateSystem _fieldStanding = default!;
    [Dependency] private IConfigurationManager _fieldConfig = default!;
    [Dependency] private SharedPopupSystem _fieldPopup = default!;

    private enum TreatmentMotion
    {
        Stationary,
        Walking,
        Blocked,
    }

    private TreatmentMotion GetTreatmentMotion(EntityUid user)
    {
        if (_fieldStanding.IsDown(user))
            return TreatmentMotion.Blocked;

        var mover = _mover.GetEffectiveMover(user);
        if (TryComp<InputMoverComponent>(mover, out var input) && input.HasDirectionalMovement)
        {
            return input.Sprinting || mover != user
                ? TreatmentMotion.Blocked
                : TreatmentMotion.Walking;
        }

        return TryComp<PhysicsComponent>(mover, out var body) && body.LinearVelocity.LengthSquared() > 0.09f
            ? TreatmentMotion.Blocked
            : TreatmentMotion.Stationary;
    }

    private bool PrepareFieldTreatment(DoAfterArgs args)
    {
        var motion = GetTreatmentMotion(args.User);
        var self = args.Target == args.User;
        if (motion == TreatmentMotion.Blocked || !self && motion != TreatmentMotion.Stationary)
        {
            _fieldPopup.PopupEntity(Loc.GetString(self ? "rucm-field-treatment-walk" : "rucm-field-treatment-stop"),
                args.User, args.User);
            return false;
        }

        args.Delay = TimeSpan.FromSeconds(Math.Max(args.Delay.TotalSeconds, args.RuMCFieldMinimumDelay));
        args.BreakOnDamage = true;
        args.DamageThreshold = Content.Shared.FixedPoint.FixedPoint2.Zero;
        args.BreakOnMove = !self;
        return true;
    }

    private bool UpdateFieldTreatment(DoAfter after, ref bool dirty)
    {
        var args = after.Args;
        var motion = GetTreatmentMotion(args.User);
        if (motion == TreatmentMotion.Blocked || args.Target != args.User && motion != TreatmentMotion.Stationary)
            return false;

        if (motion == TreatmentMotion.Walking && after.RuMCStationaryDelay == null)
        {
            var multiplier = _fieldConfig.GetCVar(
                Content.Shared._RuMC14.Medical.RuMCFieldTreatmentCVars.WalkingMultiplier);
            after.RuMCStationaryDelay = args.Delay;
            args.Delay *= float.IsFinite(multiplier) ? Math.Clamp(multiplier, 1f, 4f) : 1.5f;
            dirty = true;
        }

        return true;
    }

    private void OnFieldTreatmentGunfire(ref CMUGunFiredEvent args)
    {
        if (!TryComp<DoAfterComponent>(args.User, out var component))
            return;

        // Cancellation callbacks may start new actions on the same user.
        foreach (var after in component.DoAfters.Values.Where(after =>
                     after.Args.RuMCFieldMinimumDelay > 0 && !after.Cancelled && !after.Completed).ToArray())
        {
            InternalCancel(after, component);
            Dirty(args.User, component);
        }
    }
}
