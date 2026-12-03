using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.Clothing;

/// <summary>
///     Shows how many items a worn storage holds by setting its clothing prefix to the count, giving the
///     <c>{count}-equipped-{slot}</c> states. Used by the two bore bandolier, which like cmss13 draws each shell.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUStorageCountClothingComponent : Component
{
    /// <summary>The highest count with its own sprite; more items still show this one.</summary>
    [DataField]
    public int Max = 10;
}
