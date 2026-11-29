using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Inventory;

[RegisterComponent, NetworkedComponent]
[Access(typeof(SharedCMInventorySystem))]
public sealed partial class RMCPickupDroppedItemsComponent : Component
{
    // CMU14: only the player predicts which weapon the quick-pickup key will choose.
    public override bool SendOnlyToOwner => true;

    [DataField]
    public List<EntityUid> DroppedItems = new();
}
