using System.Linq;
using Content.Shared._RMC14.Damage;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Guardian.GuardianLink;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared.Alert;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Root;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Rounding;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Xenomorphs.Pathogen.Root;

public sealed partial class CMURootReserveSystem : EntitySystem
{
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private MobStateSystem _mob = default!;
    [Dependency] private XenoPlasmaSystem _plasma = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly HashSet<Entity<MobStateComponent>> _nearby = new();
    private readonly Dictionary<EntityUid, (EntityUid? Source, bool Critical)> _protection = new();
    private readonly HashSet<EntityUid> _providers = new();
    private TimeSpan _nextCheck;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMURootReserveComponent, MapInitEvent>((Entity<CMURootReserveComponent> ent, ref MapInitEvent _) => ShowReserve(ent));
        SubscribeLocalEvent<CMURootReserveComponent, XenoGuardianLinkActionEvent>(OnLink);
        SubscribeLocalEvent<CMURootReserveComponent, DamageChangedEvent>(OnHurt);
        SubscribeLocalEvent<CMURootReserveComponent, MobStateChangedEvent>(OnState);
        SubscribeLocalEvent<CMURootProtectionComponent, DamageModifyAfterResistEvent>(OnProtectedHit);
    }

    private void ShowReserve(Entity<CMURootReserveComponent> root)
    {
        var max = _alerts.GetMaxSeverity(root.Comp.Alert);
        var severity = max - ContentHelpers.RoundToLevels(root.Comp.Remaining.Float(), root.Comp.Capacity.Float(), max + 1);
        _alerts.ShowAlert(root.Owner, root.Comp.Alert, (short) severity,
            dynamicMessage: $"{root.Comp.Remaining} / {root.Comp.Capacity}");
    }

    private void OnLink(Entity<CMURootReserveComponent> root, ref XenoGuardianLinkActionEvent args)
    {
        var ally = args.Target;
        if (args.Handled || root.Owner == ally || !_mob.IsAlive(root) || !HasComp<XenoComponent>(ally)
            || _mob.IsDead(ally) || !_hive.FromSameHive(root.Owner, ally))
            return;

        if (root.Comp.Remaining <= 0)
        {
            _popup.PopupEntity(Loc.GetString("cmu-root-reserve-empty"), root, root);
            return;
        }

        if (!_plasma.TryRemovePlasmaPopup(root.Owner, root.Comp.LinkCost))
            return;

        args.Handled = true;
        root.Comp.LinkedAlly = ally;
        root.Comp.LinkEnds = _timing.CurTime + root.Comp.LinkDuration;
        RefreshProtection();
        _popup.PopupEntity(Loc.GetString("rmc-xeno-guardian-link-start-self", ("target", ally)), root, root);
        _popup.PopupEntity(Loc.GetString("rmc-xeno-guardian-link-start-target", ("user", root.Owner)), ally, ally);
    }

    private void OnHurt(Entity<CMURootReserveComponent> root, ref DamageChangedEvent args)
    {
        if (args.DamageDelta is { } delta && delta.GetTotal() > 0)
            root.Comp.RechargeAt = _timing.CurTime + root.Comp.RechargeDelay;
    }

    private void OnState(Entity<CMURootReserveComponent> root, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            root.Comp.LinkedAlly = null;
        RefreshProtection();
    }

    public override void Update(float frameTime)
    {
        if (_nextCheck > _timing.CurTime)
            return;
        _nextCheck = _timing.CurTime + TimeSpan.FromSeconds(0.25);

        var roots = EntityQueryEnumerator<CMURootReserveComponent>();
        while (roots.MoveNext(out var uid, out var root))
        {
            if (root.Remaining >= root.Capacity || root.RechargeAt > _timing.CurTime || !_mob.IsAlive(uid))
                continue;

            root.Remaining = FixedPoint2.Min(root.Capacity, root.Remaining + root.RechargePerSecond);
            root.RechargeAt += TimeSpan.FromSeconds(1);
            if (root.RechargeAt <= _timing.CurTime)
                root.RechargeAt = _timing.CurTime + TimeSpan.FromSeconds(1);
            ShowReserve((uid, root));
        }

        RefreshProtection();
    }

    private void RefreshProtection()
    {
        _protection.Clear();
        _providers.Clear();
        var roots = EntityQueryEnumerator<CMURootReserveComponent>();
        while (roots.MoveNext(out var uid, out var root))
        {
            if (root.Remaining <= 0 || !_mob.IsAlive(uid) || TerminatingOrDeleted(uid))
                continue;

            if (root.LinkedAlly is { } ally && root.LinkEnds > _timing.CurTime
                && !TerminatingOrDeleted(ally) && !_mob.IsDead(ally) && _hive.FromSameHive(uid, ally))
                OfferProtection(uid, ally, false);
            else
                root.LinkedAlly = null;

            _nearby.Clear();
            _lookup.GetEntitiesInRange(Transform(uid).Coordinates, root.RescueRange, _nearby, LookupFlags.Uncontained);
            foreach (var candidate in _nearby)
            {
                if (candidate.Owner != uid && HasComp<XenoComponent>(candidate) && _mob.IsCritical(candidate.Owner)
                    && _transform.InRange(uid, candidate.Owner, root.RescueRange) && _hive.FromSameHive(uid, candidate.Owner))
                    OfferProtection(uid, candidate.Owner, true);
            }
        }

        foreach (var offer in _protection.Values)
        {
            if (offer.Source is { } source)
                _providers.Add(source);
        }

        foreach (var source in _providers)
            _protection.TryAdd(source, (null, false));

        var active = EntityQueryEnumerator<CMURootProtectionComponent>();
        while (active.MoveNext(out var uid, out _))
        {
            if (!_protection.ContainsKey(uid))
                RemComp<CMURootProtectionComponent>(uid);
        }

        foreach (var (uid, offer) in _protection)
        {
            var mark = EnsureComp<CMURootProtectionComponent>(uid);
            mark.Source = offer.Source;
        }
    }

    // Prefer a critical save to a direct link. Equal offers resolve consistently to a single Root.
    private void OfferProtection(EntityUid source, EntityUid target, bool critical)
    {
        if (_protection.TryGetValue(target, out var old)
            && (old.Critical && !critical || old.Critical == critical && old.Source!.Value.Id <= source.Id))
            return;
        _protection[target] = (source, critical);
    }

    private void OnProtectedHit(Entity<CMURootProtectionComponent> target, ref DamageModifyAfterResistEvent args)
    {
        if (target.Comp.Source is not { } source || !TryComp<CMURootReserveComponent>(source, out var root)
            || TerminatingOrDeleted(source) || root.Remaining <= 0 || !_mob.IsAlive(source) || !_hive.FromSameHive(source, target.Owner))
            return;

        // Check the live state here as the target may have recovered or moved since the last range check.
        var critical = _mob.IsCritical(target.Owner)
            && _transform.InRange(source, target.Owner, root.RescueRange);
        if (!critical && (root.LinkedAlly != target.Owner || root.LinkEnds <= _timing.CurTime || _mob.IsDead(target.Owner)))
            return;

        var absorbed = DamageSpecifier.GetPositive(args.Damage) * (critical ? 1f : root.LinkFraction);
        var wanted = absorbed.GetTotal();
        if (wanted <= 0)
            return;

        if (wanted > root.Remaining)
        {
            // Distribute the last reserve proportionally; debit the exact fixed-point amount per damage type.
            var left = root.Remaining;
            var remainingDamage = wanted;
            foreach (var (type, value) in absorbed.DamageDict.ToArray())
            {
                if (value <= 0)
                    continue;
                var share = value == remainingDamage ? left : FixedPoint2.Min(left, value * (left.Float() / remainingDamage.Float()));
                absorbed.DamageDict[type] = share;
                remainingDamage -= value;
                left -= share;
            }
        }

        args.Damage -= absorbed;
        root.Remaining -= absorbed.GetTotal();
        root.RechargeAt = _timing.CurTime + root.RechargeDelay;
        ShowReserve((source, root));
        if (root.Remaining <= 0)
        {
            root.LinkedAlly = null;
            RefreshProtection();
        }
    }
}
