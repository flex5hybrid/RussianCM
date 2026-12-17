using Robust.Shared.Prototypes;

namespace Content.Shared._RuMC14.Requisitions;

/// <summary>
///     Tunes a faction vendor's items in ASRS faction requisitions.
/// </summary>
[RegisterComponent]
public sealed partial class RuMCFactionRequisitionsComponent : Component
{
    /// <summary>
    ///     Not sold through ASRS.
    /// </summary>
    [DataField]
    public HashSet<EntProtoId> Exclude = new();

    [DataField]
    public Dictionary<EntProtoId, RuMCFactionRequisitionsEntry> Entries = new();
}

/// <summary>
///     Unset fields keep the generated value.
/// </summary>
[DataDefinition]
public sealed partial class RuMCFactionRequisitionsEntry
{
    /// <summary>
    ///     Replaces the estimated price.
    /// </summary>
    [DataField]
    public int? Cost;

    /// <summary>
    ///     Per-terminal stock, 0 is unlimited.
    /// </summary>
    [DataField]
    public int? MaxStock;

    /// <summary>
    ///     Negative starts at <see cref="MaxStock"/>.
    /// </summary>
    [DataField]
    public int? StartingStock;

    [DataField]
    public TimeSpan? StockReplenishDelay;

    [DataField]
    public int? StockReplenishAmount;

    /// <summary>
    ///     Per-faction purchases per round, no restock. 0 is unlimited.
    /// </summary>
    [DataField]
    public int? RoundLimit;
}
