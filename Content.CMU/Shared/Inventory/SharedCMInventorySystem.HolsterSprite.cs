using Content.Shared.Clothing.EntitySystems;

// ReSharper disable CheckNamespace
namespace Content.Shared._RMC14.Inventory;

public abstract partial class SharedCMInventorySystem
{
    [Dependency] private ClothingSystem _cmuClothing = default!;

    /// <summary>
    /// cm13 swaps a gun belt's worn sprite to its "_g" state while a gun is holstered, this does the same through the
    /// equipped prefix so the worn sprite reads "{prefix}-equipped-BELT"
    /// </summary>
    private void UpdateHolsterEquippedPrefix(Entity<CMHolsterComponent> ent)
    {
        if (ent.Comp.FullEquippedPrefix is not { } prefix || _timing.ApplyingState)
            return;

        _cmuClothing.SetEquippedPrefix(ent, ent.Comp.Contents.Count != 0 ? prefix : null);
    }
}
