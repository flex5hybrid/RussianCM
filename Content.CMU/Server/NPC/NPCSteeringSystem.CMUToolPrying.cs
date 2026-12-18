using Content.Server.NPC.Components;
using Content.Server.NPC.Events;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Prying.Components;
using Content.Shared.Prying.Systems;
using Content.Shared.Storage;

namespace Content.Server.NPC.Systems;

/// <summary>
///     CMU14: lets NPCs without their own prying ability (e.g. hostile Working Joes) get through doors with a
///     prying tool they carry, the way a player would: bump-open doors that would open for them anyway are just
///     opened, everything else is pried with the tool under the normal prying rules (power, bolts, welds).
/// </summary>
public sealed partial class NPCSteeringSystem
{
    [Dependency] private SharedDoorSystem _cmuDoor = default!;
    [Dependency] private SharedHandsSystem _cmuHands = default!;
    [Dependency] private InventorySystem _cmuInventory = default!;

    /// <summary>
    ///     Opens or pries <paramref name="door"/> for <paramref name="npc"/>.
    ///     False when the door stays shut: no tool, or the prying rules refuse (powered, bolted, welded...).
    /// </summary>
    private bool CMUTryOpenOrPryDoor(EntityUid npc, Entity<DoorComponent> door, out DoAfterId? id)
    {
        if (CMUOpenOrPryDoor(npc, door, out id))
            return true;

        var refused = new CMUNpcDoorRefusedEvent(door);
        RaiseLocalEvent(npc, ref refused);
        return false;
    }

    private bool CMUOpenOrPryDoor(EntityUid npc, Entity<DoorComponent> door, out DoAfterId? id)
    {
        id = null;

        // Already prying it: the HTN re-plans every half second while chasing, which tears the steering down and
        // loses the do-after id. Trying again would be refused as a duplicate and read as the door refusing us.
        if (CMUFindRunningPry(npc, door) is { } running)
        {
            id = running;
            return true;
        }

        // A door that would open on a bump (public, powered) or a click (fence gates) just opens.
        if ((door.Comp.BumpOpen || door.Comp.ClickOpen) && _cmuDoor.TryOpen(door, door.Comp, npc, quiet: true))
            return true;

        if (FindPryingTool(npc) is not { } tool)
            return false;

        var draw = new CMUNpcDrawToolEvent(tool);
        RaiseLocalEvent(npc, ref draw);
        _pryingSystem.TryPry(door, npc, out id, tool);
        return id != null;
    }

    /// <summary>First enabled prying tool the NPC holds, wears, or keeps in worn storage (belts, pouches).</summary>
    public EntityUid? FindPryingTool(EntityUid npc)
    {
        foreach (var held in _cmuHands.EnumerateHeld(npc))
        {
            if (IsPryingTool(held))
                return held;
        }

        if (!_cmuInventory.TryGetContainerSlotEnumerator(npc, out var slots))
            return null;

        while (slots.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is not { } worn)
                continue;

            if (IsPryingTool(worn))
                return worn;

            if (!TryComp(worn, out StorageComponent? storage))
                continue;

            foreach (var stored in storage.Container.ContainedEntities)
            {
                if (IsPryingTool(stored))
                    return stored;
            }
        }

        return null;
    }

    /// <summary>
    ///     Drops the steering heading while an NPC waits at or works on a path obstacle (a door to pry, a wall to
    ///     smash). Without this the blended interest from the approach keeps it walking, so it never slows enough
    ///     to start, circles in front of the door, and cancels move-breaking do-afters like prying.
    /// </summary>
    private static void CMUHoldAtObstacle(NPCSteeringComponent steering)
    {
        Array.Clear(steering.Interest);
        steering.LastSteerDirection = System.Numerics.Vector2.Zero;
    }

    private DoAfterId? CMUFindRunningPry(EntityUid npc, EntityUid door)
    {
        if (!TryComp(npc, out DoAfterComponent? doAfters))
            return null;

        foreach (var doAfter in doAfters.DoAfters.Values)
        {
            if (!doAfter.Cancelled && !doAfter.Completed && doAfter.Args.Target == door &&
                doAfter.Args.Event is DoorPryDoAfterEvent)
            {
                return new DoAfterId(npc, doAfter.Index);
            }
        }

        return null;
    }

    private bool IsPryingTool(EntityUid uid)
    {
        return TryComp(uid, out PryingComponent? prying) && prying.Enabled;
    }
}
