using Content.Shared.Coordinates;
using Content.Shared._RMC14.Actions;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Heal;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.HiveLeader;
using Content.Shared._RMC14.Xenonids.Plasma;
using Content.Shared._RMC14.Xenonids.Watch;
using Content.Shared.Actions;
using Robust.Shared.Timing;

namespace Content.Shared.CMU14.Xenonids.Watch;

/// <summary>
/// Handles the action buttons on the CMU xeno watch window.
/// Plasma transfer deliberately reuses CMU's existing transfer action instead of the
/// DwarfMarineCorps implementation, as requested.
/// </summary>
public sealed partial class CMUXenoWatchActionsSystem : EntitySystem
{
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private HiveLeaderSystem _hiveLeader = default!;
    [Dependency] private SharedRMCActionsSystem _rmcActions = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        Subs.BuiEvents<XenoComponent>(XenoWatchUIKey.Key,
            subs =>
            {
                subs.Event<CMUXenoWatchBuiHealingMsg>(OnHealing);
                subs.Event<CMUXenoWatchBuiLeaderMsg>(OnLeader);
            });

        Subs.BuiEvents<XenoPlasmaComponent>(XenoWatchUIKey.Key,
            subs =>
            {
                subs.Event<CMUXenoWatchBuiTransferPlasmaMsg>(OnTransferPlasma);
            });
    }

    private void OnHealing(Entity<XenoComponent> xeno, ref CMUXenoWatchBuiHealingMsg args)
    {
        if (!TryGetEntity(args.Target, out var target))
            return;

        var ev = new XenoHealActionEvent { Target = target.Value.ToCoordinates() };

        foreach (var action in _rmcActions.GetActionsWithEvent<XenoHealActionEvent>(xeno))
        {
            if (_actions.IsCooldownActive(action, _timing.CurTime))
                continue;

            _actions.PerformAction(xeno.Owner, action, ev);
            break;
        }
    }

    private void OnTransferPlasma(Entity<XenoPlasmaComponent> xeno, ref CMUXenoWatchBuiTransferPlasmaMsg args)
    {
        if (!TryGetEntity(args.Target, out var target))
            return;

        foreach (var action in _rmcActions.GetActionsWithEvent<XenoTransferPlasmaActionEvent>(xeno))
        {
            if (_actions.IsCooldownActive(action, _timing.CurTime))
                continue;

            if (!_actions.SetEventTarget(action, target.Value))
                continue;

            _actions.PerformAction(xeno.Owner, action);
            break;
        }
    }

    private void OnLeader(Entity<XenoComponent> xeno, ref CMUXenoWatchBuiLeaderMsg args)
    {
        if (!TryGetEntity(args.Target, out var target) ||
            !HasComp<HiveLeaderGranterComponent>(xeno.Owner) ||
            !_hive.FromSameHive(xeno.Owner, target.Value))
        {
            return;
        }

        _hiveLeader.ToggleLeaderForWatch(xeno.Owner, target.Value);
    }
}
