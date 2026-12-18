using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._RMC14.Inventory;

public abstract partial class SharedCMInventorySystem
{
    private void OnDroppedItemsGetState(Entity<RMCPickupDroppedItemsComponent> ent, ref ComponentGetState args)
    {
        var items = new List<NetEntity>(ent.Comp.DroppedItems.Count);
        foreach (var item in ent.Comp.DroppedItems)
        {
            if (TryGetNetEntity(item, out var net) && net != NetEntity.Invalid)
                items.Add(net.Value);
        }

        args.State = new DroppedItemsState(items);
    }

    private void OnDroppedItemsHandleState(Entity<RMCPickupDroppedItemsComponent> ent, ref ComponentHandleState args)
    {
        if (args.Current is DroppedItemsState state)
            EnsureEntityList<RMCPickupDroppedItemsComponent>(state.Items, ent, ent.Comp.DroppedItems);
    }

    [Serializable, NetSerializable]
    private sealed class DroppedItemsState(List<NetEntity> items) : ComponentState
    {
        public readonly List<NetEntity> Items = items;
    }
}
