using Content.Shared._RMC14.Clothing;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Item;
using Content.Shared.Storage;
using Robust.Shared.Containers;

namespace Content.Shared.CMU14.Clothing;

public sealed partial class CMUStorageCountClothingSystem : EntitySystem
{
    [Dependency] private ClothingSystem _clothing = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedItemSystem _item = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUStorageCountClothingComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMUStorageCountClothingComponent, EntInsertedIntoContainerMessage>(OnInserted);
        SubscribeLocalEvent<CMUStorageCountClothingComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnMapInit(Entity<CMUStorageCountClothingComponent> ent, ref MapInitEvent args)
    {
        Refresh(ent);
    }

    private void OnInserted(Entity<CMUStorageCountClothingComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == StorageComponent.ContainerId)
            Refresh(ent);
    }

    private void OnRemoved(Entity<CMUStorageCountClothingComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID == StorageComponent.ContainerId)
            Refresh(ent);
    }

    private void Refresh(Entity<CMUStorageCountClothingComponent> ent)
    {
        if (!TryComp(ent, out StorageComponent? storage) || storage.Container == null)
            return;

        var count = Math.Min(storage.Container.ContainedEntities.Count, ent.Comp.Max);
        _clothing.SetEquippedPrefix(ent, count.ToString());

        // Carried in armor that shows what it holds: redraw the armor.
        if (_container.TryGetContainingContainer((ent.Owner, null, null), out var container) &&
            HasComp<OuterClothingAccessoryHolderComponent>(container.Owner))
        {
            _item.VisualsChanged(container.Owner);
        }
    }
}
