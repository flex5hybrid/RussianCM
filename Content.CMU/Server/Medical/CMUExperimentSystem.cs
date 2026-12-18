using Content.Server.Administration.Logs;
using Content.Server.CMU14.Threats.Mobs.Biomorph;
using Content.Shared._RMC14.Synth;
using Content.Shared.Chemistry.Events;
using Content.Shared.CMU.Chemistry.Effects.Special;
using Content.Shared.CMU14.Medical;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;

namespace Content.Server.CMU14.Medical;

public sealed partial class CMUExperimentSystem : EntitySystem
{
    [Dependency] private BiomorphInfectionSystem _biomorph = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IAdminLogManager _log = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUExperimentComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<CMUExperimentComponent, CMUExperimentDoAfterEvent>(OnCompleted);
    }

    private bool Living(EntityUid target)
        => HasComp<MobStateComponent>(target) && !_mobs.IsDead(target) && !HasComp<SynthComponent>(target);

    private void OnAfterInteract(Entity<CMUExperimentComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || ent.Comp.Effect == CMUExperimentEffect.None ||
            !args.CanReach || args.Target is not { } target)
            return;

        args.Handled = true;
        if (!Living(target))
        {
            _popup.PopupEntity(Loc.GetString("cmu-experiment-invalid"), ent, args.User);
            return;
        }

        if (_doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, ent.Comp.Delay,
                new CMUExperimentDoAfterEvent(), ent, target, ent)
            {
                NeedHand = true,
                BreakOnMove = true,
                BreakOnDamage = true,
                RequireCanInteract = true,
            }))
        {
            Announce("cmu-experiment-start", args.User, target);
            _log.Add(LogType.ForceFeed, LogImpact.High,
                $"{ToPrettyString(args.User):user} started applying {ToPrettyString(ent):item} to {ToPrettyString(target):target}");
        }
    }

    private void OnCompleted(Entity<CMUExperimentComponent> ent, ref CMUExperimentDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Args.Target is not { } target || args.Args.Used != ent.Owner ||
            TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent))
            return;

        args.Handled = true;
        if (!TryApply(ent, args.User, target))
            _popup.PopupEntity(Loc.GetString("cmu-experiment-invalid"), ent, args.User);
    }

    internal bool TryApply(Entity<CMUExperimentComponent> ent, EntityUid user, EntityUid target)
    {
        if (TerminatingOrDeleted(ent) || EntityManager.IsQueuedForDeletion(ent) || !Living(target))
            return false;

        // Respect injection protection and reject redirects to anything outside the completed action.
        var self = new SelfBeforeInjectEvent(user, ent, target);
        RaiseLocalEvent(user, self);
        if (self.Cancelled || self.TargetGettingInjected != target)
            return false;

        var attempt = new TargetBeforeInjectEvent(user, ent, target);
        RaiseLocalEvent(target, ref attempt);
        if (attempt.Cancelled || attempt.TargetGettingInjected != target)
            return false;

        var applied = ent.Comp.Effect switch
        {
            CMUExperimentEffect.Biomorph => _biomorph.TryInfect(target),
            CMUExperimentEffect.Bloodburster => Bloodbursting.TryImplant(EntityManager, target,
                "CMU14XenoBloodburster", TimeSpan.FromSeconds(40)),
            _ => false,
        };
        if (!applied)
            return false;

        _log.Add(LogType.ForceFeed, LogImpact.Extreme,
            $"{ToPrettyString(user):user} used {ToPrettyString(ent):item} on {ToPrettyString(target):target} ({ent.Comp.Effect})");
        Announce("cmu-experiment-used", user, target);
        QueueDel(ent);
        return true;
    }

    private void Announce(LocId message, EntityUid user, EntityUid target)
        => _popup.PopupEntity(Loc.GetString(message,
            ("user", Identity.Entity(user, EntityManager)),
            ("target", Identity.Entity(target, EntityManager))), target, PopupType.MediumCaution);
}
