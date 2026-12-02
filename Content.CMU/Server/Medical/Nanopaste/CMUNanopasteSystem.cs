using Content.Shared._RMC14.Damage;
using Content.Shared._RMC14.Synth;
using Content.Shared.Damage;
using Content.Shared.CMU14.Medical.Nanopaste;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Stacks;
using Robust.Shared.Audio.Systems;

namespace Content.Server.CMU14.Medical.Nanopaste;

public sealed partial class CMUNanopasteSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private DamageableSystem _damageable = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedRMCDamageableSystem _rmcDamageable = default!;
    [Dependency] private SharedStackSystem _stack = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUNanopasteComponent, AfterInteractEvent>(OnAfterInteract);
    }

    private void OnAfterInteract(Entity<CMUNanopasteComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !HasComp<SynthComponent>(target))
            return;

        args.Handled = true;
        if (!TryComp(target, out DamageableComponent? damageable) || _damageable.GetTotalDamage((target, damageable)) <= FixedPoint2.Zero)
        {
            _popup.PopupEntity(Loc.GetString("cmu-nanopaste-nothing-to-fix"), args.User, args.User);
            return;
        }

        if (!_stack.TryUse(ent.Owner, 1))
            return;

        DamageSpecifier? heal = null;
        foreach (var (group, amount) in ent.Comp.Heal)
        {
            heal = _rmcDamageable.DistributeHealingCached((target, damageable), group, amount, heal);
        }

        if (heal != null)
            _damageable.TryChangeDamage(target, heal, true, false, damageable, origin: args.User, tool: ent);
        _audio.PlayPvs(ent.Comp.Sound, target);

        var user = Identity.Entity(args.User, EntityManager);
        var targetName = Identity.Entity(target, EntityManager);
        var self = args.User == target
            ? Loc.GetString("cmu-nanopaste-apply-self")
            : Loc.GetString("cmu-nanopaste-apply-user", ("target", targetName));
        _popup.PopupEntity(self, Loc.GetString("cmu-nanopaste-apply-others", ("user", user), ("target", targetName)),
            args.User, args.User);
    }
}
