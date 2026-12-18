namespace Content.Shared.CMU14.Squads.Preference;

/// <summary>
/// The regular platoon squads of GOVFOR and OPFOR, in matching order: the squad at an index on one side
/// mirrors the squad at the same index on the other (Alpha/Sierra, Bravo/Tango, Charlie/Uniform).
/// A character's squad preference names one squad, and that index is honored on whichever side they join.
/// </summary>
public static class CMUPlatoonSquads
{
    public static readonly string[] Govfor = { "SquadGovfor", "SquadGovforBravo", "SquadGovforCharlie" };

    public static readonly string[] Opfor = { "SquadOpfor", "SquadOpforBravo", "SquadOpforCharlie" };

    /// <summary>
    /// The index of <paramref name="squadId"/> on either side, or -1 when it is not a regular platoon squad.
    /// </summary>
    public static int GetSlot(string? squadId)
    {
        if (string.IsNullOrEmpty(squadId))
            return -1;

        var slot = Array.IndexOf(Govfor, squadId);
        return slot >= 0 ? slot : Array.IndexOf(Opfor, squadId);
    }

    /// <summary>
    /// The squad among <paramref name="candidates"/> that mirrors <paramref name="preference"/>, if any.
    /// </summary>
    public static string? GetPreferred(string? preference, IReadOnlyList<string> candidates)
    {
        var slot = GetSlot(preference);
        return slot >= 0 && slot < candidates.Count ? candidates[slot] : null;
    }
}
