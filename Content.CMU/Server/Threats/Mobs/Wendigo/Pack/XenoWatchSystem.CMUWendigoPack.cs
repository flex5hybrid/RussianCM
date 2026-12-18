using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Watch;
using Content.Shared.CMU14.Threats.Mobs.Wendigo.Pack;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.FixedPoint;
using Robust.Shared.Player;

namespace Content.Server._RMC14.Xenonids.Watch;

// CMU14: Wendigo pack members have no hive or queen but reuse the xeno watch UI to watch each other.
public sealed partial class XenoWatchSystem
{
    private void InitializeCMUWendigoPack()
    {
        SubscribeLocalEvent<CMUWendigoPackComponent, XenoWatchActionEvent>(OnCMUWendigoPackWatchAction);

        Subs.BuiEvents<CMUWendigoPackComponent>(XenoWatchUIKey.Key,
            subs =>
            {
                subs.Event<XenoWatchBuiMsg>(OnCMUWendigoPackWatchBui);
                subs.Event<CMUXenoWatchBuiStopMsg>(OnCMUWendigoPackWatchStop);
            });
    }

    /// <summary>
    /// True when a non-xeno pack member watches another pack member; hive and queen checks are skipped.
    /// </summary>
    private bool IsCMUWendigoPackWatch(EntityUid watcher, EntityUid toWatch)
    {
        return !HasComp<XenoComponent>(watcher) &&
               HasComp<CMUWendigoPackComponent>(watcher) &&
               HasComp<CMUWendigoPackComponent>(toWatch);
    }

    private void OnCMUWendigoPackWatchAction(Entity<CMUWendigoPackComponent> ent, ref XenoWatchActionEvent args)
    {
        // A pack member that is also a xeno uses the hive list instead.
        if (args.Handled || HasComp<XenoComponent>(ent))
            return;

        args.Handled = true;

        _ui.OpenUi(ent.Owner, XenoWatchUIKey.Key, ent.Owner);

        if (BuildCMUWendigoPackState(ent) is { } state)
            _ui.SetUiState(ent.Owner, XenoWatchUIKey.Key, state);
    }

    /// <summary>
    /// Rebuilds the pack member list while a pack member has the watch window open.
    /// </summary>
    private void UpdateCMUWendigoPackWatches()
    {
        var query = EntityQueryEnumerator<CMUWendigoPackComponent>();
        while (query.MoveNext(out var uid, out var pack))
        {
            // Xeno pack members use the hive watch list instead.
            if (HasComp<XenoComponent>(uid) || !_ui.IsUiOpen(uid, XenoWatchUIKey.Key))
                continue;

            if (BuildCMUWendigoPackState((uid, pack)) is { } state)
                _ui.SetUiState(uid, XenoWatchUIKey.Key, state);
        }
    }

    private CMUXenoWatchBuiState BuildCMUWendigoPackState(Entity<CMUWendigoPackComponent> ent)
    {
        var members = new List<CMUXeno>();
        var query = EntityQueryEnumerator<CMUWendigoPackComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out var metaData))
        {
            if (uid == ent.Owner || _mobState.IsDead(uid))
                continue;

            var health = FixedPoint2.New(1);
            if (TryComp<DamageableComponent>(uid, out var damageable) &&
                _cmuWatchThreshold.TryGetIncapPercentage(uid, _cmuWatchDamageable.GetTotalDamage((uid, damageable)), out var incap))
            {
                health = 1 - incap.Value;
            }

            members.Add(new CMUXeno(
                GetNetEntity(uid),
                Name(uid, metaData),
                metaData.EntityPrototype?.ID,
                health,
                GetCMUPlasmaPercentage(uid),
                0));
        }

        members.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return new CMUXenoWatchBuiState(members, 0, members.Count, 0, 0);
    }

    private void OnCMUWendigoPackWatchBui(Entity<CMUWendigoPackComponent> ent, ref XenoWatchBuiMsg args)
    {
        if (HasComp<XenoComponent>(ent))
            return;

        if (!TryGetEntity(args.Target, out var target) ||
            !IsCMUWendigoPackWatch(ent.Owner, target.Value) ||
            _mobState.IsDead(target.Value))
        {
            return;
        }

        Watch(ent.Owner, target.Value);
    }

    private void OnCMUWendigoPackWatchStop(Entity<CMUWendigoPackComponent> ent, ref CMUXenoWatchBuiStopMsg args)
    {
        if (HasComp<XenoComponent>(ent) || !TryComp(ent, out ActorComponent? actor))
            return;

        Unwatch(ent.Owner, actor.PlayerSession);
    }
}
