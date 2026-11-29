using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Inventory;

// CMU14: [RegisterComponent, NetworkedComponent]
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
[Access(typeof(SharedCMInventorySystem))]
public sealed partial class RMCPickupDroppedItemsComponent : Component
{
    // CMU14: only the player predicts which weapon the quick-pickup key will choose.
    public override bool SendOnlyToOwner => true;

    // CMU14: [DataField]
    [DataField, AutoNetworkedField]
    public List<EntityUid> DroppedItems = new();
}
