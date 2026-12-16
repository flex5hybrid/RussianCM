namespace Content.Shared._RMC14.Xenonids;

public sealed partial class XenoComponent
{
    /// <summary>
    /// Whether the CMU watch window refreshes this xeno's entry periodically.
    /// </summary>
    [DataField]
    public bool CMURefresh = true;

    /// <summary>
    /// Whether this caste is listed in the CMU watch window hive counts.
    /// Strains, hidden variants and non-playable castes opt out through this field.
    /// </summary>
    [DataField]
    public bool CMUShowInWatchWindowCounts = true;

    /// <summary>
    /// Whether this caste gets a button in the CMU watch window's tier filter.
    /// The king stays in the xeno list but is hidden from the filter through this field.
    /// </summary>
    [DataField("showInWatchWindowFilter")]
    public bool CMUShowInWatchWindowFilter = true;

    /// <summary>
    /// Whether this caste is shown with the king crown/bar and sorted near the top of the CMU
    /// watch window. Used by the Xenomorph King and the Neomorph Matriarch.
    /// </summary>
    [DataField("watchWindowKing")]
    public bool CMUWatchWindowKing;

    // Royal castes bypass the evolution budget, but the roster still needs a display tier.
    [DataField("cmuDisplayTier")]
    public int? CMUDisplayTier;

    public int DisplayTier => CMUDisplayTier ?? Tier;
}
