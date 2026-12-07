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
}
