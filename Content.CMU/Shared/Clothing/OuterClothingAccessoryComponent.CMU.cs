namespace Content.Shared._RMC14.Clothing;

public sealed partial class OuterClothingAccessoryComponent
{
    /// <summary>
    ///     Prefix the shown state with the item's clothing prefix, so a stored bandolier shows the shells it holds.
    /// </summary>
    [DataField("cmuPrefixState")]
    public bool CMUPrefixState;
}
