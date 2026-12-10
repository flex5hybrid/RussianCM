using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Weapons.Ranged.ChargePack;

/// <summary>
/// Attachable that puts <see cref="Refund"/> shots' worth of charge back into the gun's charge pack for every
/// <see cref="ShotsPerRefund"/> shots fired.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUChargePackRecyclerComponent : Component
{
    [DataField]
    public int ShotsPerRefund = 4;

    [DataField]
    public int Refund = 1;

    [ViewVariables]
    public int Counter;
}

/// <summary>A disposable cell: it can't go into a recharger.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUNonRechargeableComponent : Component
{
    [DataField]
    public LocId Popup = "cmu-cell-non-rechargeable";
}
