using Robust.Shared.GameStates;

namespace Content.Shared._RMC14.Inventory;

public sealed partial class CMHolsterComponent
{
    /// <summary>Covering outerwear can hide the contents of this holster on examine.</summary>
    [DataField, AutoNetworkedField]
    public bool Concealable;

    /// <summary>Equipped prefix used while a gun is holstered, e.g. "full" picks full-equipped-BELT.</summary>
    [DataField, AutoNetworkedField]
    public string? FullEquippedPrefix;
}
