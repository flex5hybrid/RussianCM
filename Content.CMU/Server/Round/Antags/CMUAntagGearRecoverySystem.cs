using System.Linq;
using Content.Server.Antag;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Roles;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Round.Antags;

/// <summary>
///     Antag starting gear goes into fixed slots, and when the job already filled that slot the item was deleted.
///     A WY agent with full pockets lost their data link that way (BUG-1524). This puts anything that never
///     arrived into the antag's own bags, or a free hand. Never the floor, where it would out them.
/// </summary>
public sealed class CMUAntagGearRecoverySystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private SharedStorageSystem _storage = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<AfterAntagEntitySelectedEvent>(OnAntagSelected);
    }

    private void OnAntagSelected(ref AfterAntagEntitySelectedEvent args)
    {
        if (args.Def.StartingGear is not { } gearId || !_prototypes.TryIndex(gearId, out var gear))
            return;

        var antag = args.EntityUid;
        // Count the original inventory once. A single recovered bundle must
        // not satisfy both bounty hunter pockets, even when cash stacks merge.
        var carried = _inventory.GetHandOrInventoryEntities(antag)
            .SelectMany(Contents)
            .Select(uid => MetaData(uid).EntityPrototype?.ID)
            .ToList();
        // RuMC edit start: also recover storage gear
        var items = gear.Equipment.Values.Select(id => id.Id)
            .Concat(gear.Storage.Values.SelectMany(list => list).Select(id => id.Id));
        foreach (var item in items)
        // RuMC edit end
        {
            if (carried.Remove(item)) // RuMC edit
                continue;

            var spawned = Spawn(item, Transform(antag).Coordinates);
            if (!TryPlace(antag, spawned))
                Del(spawned);
        }
    }

    private IEnumerable<EntityUid> Contents(EntityUid uid)
    {
        yield return uid;
        if (!TryComp(uid, out ContainerManagerComponent? manager))
            yield break;

        foreach (var container in manager.Containers.Values)
        foreach (var contained in container.ContainedEntities)
        foreach (var item in Contents(contained))
            yield return item;
    }

    private bool TryPlace(EntityUid antag, EntityUid item)
    {
        if (TryStow(antag, item) || _hands.TryPickupAnyHand(antag, item, checkActionBlocker: false))
            return true;

        // An arbiter starts with both hands full and a satchel. Move a small
        // held item into their own bag so a bulky organizer pack fits in hand.
        foreach (var held in _hands.EnumerateHeld(antag).ToArray())
        {
            if (TryStow(antag, held))
                return _hands.TryPickupAnyHand(antag, item, checkActionBlocker: false);
        }

        return false;
    }

    private bool TryStow(EntityUid antag, EntityUid item)
    {
        foreach (var bag in _inventory.GetHandOrInventoryEntities(antag))
        {
            if (bag != item && TryComp(bag, out StorageComponent? storage) &&
                _storage.Insert(bag, item, out _, user: antag, storageComp: storage, playSound: false))
            {
                return true;
            }
        }

        return false;
    }
}
