using Content.Server.NPC.Events;
using Content.Shared._RMC14.Repairable;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.DoAfter;
using Content.Shared.Inventory;
using Content.Shared.Medical;
using Content.Shared.Mobs;
using Content.Shared.PowerCell;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tools.Components;
using Content.Shared.Tools.Systems;
using Robust.Shared.Containers;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     The tools a hostile Joe carries: it takes one out of a pocket, belt or pack into a hand to use it, and puts it
///     back once it is done with it (or drops it, with nowhere left to put it). Also hands out the reset key some
///     Joes carry, and the line a Joe says over whatever it just killed.
/// </summary>
public sealed partial class CMUHostileWorkingJoeSystem
{
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedStorageSystem _storage = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private PowerCellSystem _powerCell = default!;

    /// <summary>Worn storage the Joe puts tools back into, most fitting first.</summary>
    private static readonly string[] StowSlots = { "belt", "back", "pocket1", "pocket2", "suitstorage" };

    private static readonly string[] Pockets = { "pocket1", "pocket2" };

    private void InitializeTools()
    {
        SubscribeLocalEvent<CMUHostileWorkingJoeComponent, CMUNpcDrawToolEvent>(OnDrawTool);
        SubscribeLocalEvent<MobStateChangedEvent>(OnAnyMobStateChanged);
    }

    private void OnDrawTool(Entity<CMUHostileWorkingJoeComponent> ent, ref CMUNpcDrawToolEvent args)
    {
        DrawTool(ent, args.Tool, _timing.CurTime);
    }

    /// <summary>
    ///     First item matching <paramref name="match"/> the Joe holds, wears, or keeps one level deep in worn
    ///     storage (belts, packs, pouches).
    /// </summary>
    private EntityUid? FindTool(EntityUid joe, Func<EntityUid, bool> match)
    {
        foreach (var held in _hands.EnumerateHeld(joe))
        {
            if (match(held))
                return held;
        }

        if (!_inventory.TryGetContainerSlotEnumerator(joe, out var slots))
            return null;

        while (slots.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is not { } worn)
                continue;

            if (match(worn))
                return worn;

            if (!TryComp(worn, out StorageComponent? storage))
                continue;

            foreach (var stored in storage.Container.ContainedEntities)
            {
                if (match(stored))
                    return stored;
            }
        }

        return null;
    }

    /// <summary>A lit-able blowtorch with fuel for at least one weld, and above the spent fraction.</summary>
    private bool IsUsableWelder(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid uid)
    {
        if (!HasComp<BlowtorchComponent>(uid))
            return false;

        if (!TryComp(uid, out WelderComponent? welder))
            return true;

        var (fuel, capacity) = _tool.GetWelderFuelAndCapacity(uid, welder);
        return fuel >= ent.Comp.RepairFuel && fuel > capacity * ent.Comp.SpentWelderFraction;
    }

    private bool IsSpentWelder(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid uid)
    {
        if (!HasComp<BlowtorchComponent>(uid) || !TryComp(uid, out WelderComponent? welder))
            return false;

        var (fuel, capacity) = _tool.GetWelderFuelAndCapacity(uid, welder);
        return fuel <= capacity * ent.Comp.SpentWelderFraction;
    }

    private bool IsCable(EntityUid uid)
    {
        return HasComp<RMCCableCoilComponent>(uid);
    }

    /// <summary>A reset key with charge left for a reboot.</summary>
    private bool IsChargedResetKey(EntityUid uid)
    {
        return HasComp<DefibrillatorComponent>(uid) && _powerCell.HasActivatableCharge(uid);
    }

    /// <summary>
    ///     Takes <paramref name="tool"/> into a free hand, remembering where it came from so it can go back there.
    ///     False when it can't be held (hands full), in which case the Joe uses it from where it is.
    /// </summary>
    private bool DrawTool(Entity<CMUHostileWorkingJoeComponent> ent, EntityUid tool, TimeSpan now)
    {
        if (_hands.IsHolding(ent.Owner, tool))
        {
            if (ent.Comp.DrawnTool == tool)
                ent.Comp.StowAt = now + ent.Comp.StowDelay;

            return true;
        }

        // One tool out at a time.
        if (ent.Comp.DrawnTool is { } previous && previous != tool)
            StowTool(ent);

        EntityUid? from = null;
        string? slot = null;
        if (_container.TryGetContainingContainer(tool, out var container))
        {
            if (container.Owner == ent.Owner)
                slot = container.ID;
            else if (HasComp<StorageComponent>(container.Owner))
                from = container.Owner;
        }

        if (!_hands.TryPickupAnyHand(ent, tool, checkActionBlocker: false, animate: false))
            return false;

        ent.Comp.DrawnTool = tool;
        ent.Comp.DrawnFrom = from;
        ent.Comp.DrawnSlot = slot;
        ent.Comp.StowAt = now + ent.Comp.StowDelay;
        return true;
    }

    /// <summary>Puts a drawn tool away once nothing is using it, and at once if it is a spent blowtorch.</summary>
    private void UpdateDrawnTool(Entity<CMUHostileWorkingJoeComponent> ent, TimeSpan now)
    {
        if (ent.Comp.DrawnTool is not { } tool)
            return;

        if (TerminatingOrDeleted(tool) || !_hands.IsHolding(ent.Owner, tool))
        {
            ClearDrawnTool(ent);
            return;
        }

        if (IsSpentWelder(ent, tool))
        {
            CancelDoAftersUsing(ent, tool);
            StowTool(ent);
            return;
        }

        if (IsUsing(ent, tool))
        {
            ent.Comp.StowAt = now + ent.Comp.StowDelay;
            return;
        }

        if (now >= ent.Comp.StowAt)
            StowTool(ent);
    }

    /// <summary>Back where it came from, else a belt, pack or pocket, else onto the floor.</summary>
    private void StowTool(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        if (ent.Comp.DrawnTool is not { } tool)
            return;

        var from = ent.Comp.DrawnFrom;
        var slot = ent.Comp.DrawnSlot;
        ClearDrawnTool(ent);

        if (TerminatingOrDeleted(tool) || !_hands.IsHolding(ent.Owner, tool))
            return;

        if (_toggle.IsActivated(tool))
            _toggle.TryDeactivate(tool, ent, predicted: false, showPopup: false);

        if (from is { } storage && IsWornBy(ent, storage) && TryStore(ent, storage, tool))
            return;

        if (slot != null && _inventory.TryEquip(ent, tool, slot, silent: true))
            return;

        foreach (var stowSlot in StowSlots)
        {
            if (_inventory.TryGetSlotEntity(ent, stowSlot, out var worn) && TryStore(ent, worn.Value, tool))
                return;
        }

        foreach (var pocket in Pockets)
        {
            if (_inventory.TryEquip(ent, tool, pocket, silent: true))
                return;
        }

        _hands.TryDrop(ent.Owner, tool, checkActionBlocker: false);
    }

    private bool TryStore(EntityUid joe, EntityUid storage, EntityUid item)
    {
        return TryComp(storage, out StorageComponent? comp) &&
               _storage.Insert(storage, item, out _, user: joe, storageComp: comp, playSound: false);
    }

    /// <summary>Whether <paramref name="storage"/> is worn by the Joe, directly or one level down.</summary>
    private bool IsWornBy(EntityUid joe, EntityUid storage)
    {
        if (!_container.TryGetContainingContainer(storage, out var container))
            return false;

        if (container.Owner == joe)
            return true;

        return _container.TryGetContainingContainer(container.Owner, out var outer) && outer.Owner == joe;
    }

    private void ClearDrawnTool(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        ent.Comp.DrawnTool = null;
        ent.Comp.DrawnFrom = null;
        ent.Comp.DrawnSlot = null;
    }

    /// <summary>Whether a running do-after of the Joe's (a weld, a pry, a reboot) is using <paramref name="tool"/>.</summary>
    private bool IsUsing(EntityUid joe, EntityUid tool)
    {
        if (!TryComp(joe, out DoAfterComponent? doAfters))
            return false;

        foreach (var doAfter in doAfters.DoAfters.Values)
        {
            if (!doAfter.Cancelled && !doAfter.Completed && doAfter.Args.Used == tool)
                return true;
        }

        return false;
    }

    private void CancelDoAftersUsing(EntityUid joe, EntityUid tool)
    {
        if (!TryComp(joe, out DoAfterComponent? doAfters))
            return;

        _cancel.Clear();
        foreach (var doAfter in doAfters.DoAfters.Values)
        {
            if (!doAfter.Cancelled && !doAfter.Completed && doAfter.Args.Used == tool)
                _cancel.Add(doAfter.Index);
        }

        foreach (var index in _cancel)
        {
            _doAfter.Cancel(new DoAfterId(joe, index), doAfters);
        }
    }

    private readonly List<ushort> _cancel = new();

    /// <summary>The running weld or reboot this Joe is doing, if any.</summary>
    private DoAfterId? FindRunningRepair(EntityUid joe)
    {
        if (!TryComp(joe, out DoAfterComponent? doAfters))
            return null;

        foreach (var doAfter in doAfters.DoAfters.Values)
        {
            if (!doAfter.Cancelled && !doAfter.Completed &&
                doAfter.Args.Event is Content.Shared._RMC14.Synth.RMCSynthRepairEvent or DefibrillatorZapDoAfterEvent)
            {
                return new DoAfterId(joe, doAfter.Index);
            }
        }

        return null;
    }

    /// <summary>Rolled at map init; stowed in a belt, pack or free pocket once the inventory exists.</summary>
    private void GivePendingResetKey(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        if (!ent.Comp.PendingResetKey || ent.Comp.ResetKey is not { } proto)
            return;

        ent.Comp.PendingResetKey = false;
        var key = Spawn(proto, _transform.GetMapCoordinates(ent));
        foreach (var stowSlot in StowSlots)
        {
            if (_inventory.TryGetSlotEntity(ent, stowSlot, out var worn) && TryStore(ent, worn.Value, key))
                return;
        }

        foreach (var pocket in Pockets)
        {
            if (_inventory.TryEquip(ent, key, pocket, silent: true, force: true))
                return;
        }

        Log.Warning($"Hostile Working Joe {ToPrettyString(ent)} had nowhere to keep its {proto}");
        QueueDel(key);
    }

    /// <summary>A Joe says a line over a mob it killed, or one it was going for that died.</summary>
    private void OnAnyMobStateChanged(MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || args.OldMobState == MobState.Dead)
            return;

        var dead = args.Target;
        if (args.Origin is { } origin && origin != dead &&
            TryComp(origin, out CMUHostileWorkingJoeComponent? killer) &&
            _mobState.IsAlive(origin))
        {
            TrySayKillLine((origin, killer));
            return;
        }

        var query = EntityQueryEnumerator<CMUHostileWorkingJoeComponent, Content.Server.NPC.HTN.HTNComponent>();
        while (query.MoveNext(out var uid, out var joe, out var htn))
        {
            if (uid == dead || !_mobState.IsAlive(uid) ||
                !htn.Blackboard.TryGetValue<EntityUid>(TargetKey, out var target, EntityManager) || target != dead)
            {
                continue;
            }

            TrySayKillLine((uid, joe));
        }
    }

    private void TrySayKillLine(Entity<CMUHostileWorkingJoeComponent> ent)
    {
        var now = _timing.CurTime;
        if (now < ent.Comp.NextKill)
            return;

        // Kills beat the line spacing: the moment matters more than whatever was said a second ago.
        ent.Comp.NextLine = TimeSpan.Zero;
        if (TrySayLine(ent, ent.Comp.KillLines))
            ent.Comp.NextKill = now + ent.Comp.KillCooldown;
    }
}
