namespace Content.Shared.CMU14.Weapons.AmmoCounter;

/// <summary>
/// Shows an energy gun's charge as a bar with a percentage in the hand HUD, instead of a box per shot. Reads the
/// gun's own battery, or the battery of the pack in its magazine slot.
/// </summary>
[RegisterComponent]
public sealed partial class CMUChargeBarComponent : Component
{
    [DataField]
    public Color Color = Color.FromHex("#ff4a3d");

    /// <summary>At or below this fraction of charge the bar turns <see cref="LowColor"/>.</summary>
    [DataField]
    public float LowAt = 0.2f;

    [DataField]
    public Color LowColor = Color.FromHex("#8a1414");
}
