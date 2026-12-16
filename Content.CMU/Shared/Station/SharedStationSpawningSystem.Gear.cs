using Content.Shared.Storage;
using Robust.Shared.GameObjects;

namespace Content.Shared.Station;

public abstract partial class SharedStationSpawningSystem
{
    private bool CMUTryCarryGear(EntityUid wearer, EntityUid item)
    {
        if (_handsQuery.HasComp(wearer) && _handsSystem.TryPickupAnyHand(wearer, item, checkActionBlocker: false))
            return true;

        foreach (var bag in InventorySystem.GetHandOrInventoryEntities(wearer))
        {
            if (TryComp(bag, out StorageComponent? storage) &&
                _storage.Insert(bag, item, out _, storageComp: storage, playSound: false))
                return true;
        }

        return false;
    }
}
