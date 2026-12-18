using Content.Shared.Preferences;

namespace Content.Client.Lobby;

/// <summary>Uses the server's live slot range. Creation must also fit the initial preferences snapshot.</summary>
internal static class CmuPersonnelFiles
{
    public static bool InRange(int slot, int limit)
        => slot >= 0 && slot < limit;

    public static int? FreeSlot(IReadOnlyDictionary<int, HumanoidCharacterProfile> characters,
        int limit, int creationLimit)
    {
        var end = Math.Min(limit, creationLimit);
        for (var slot = 0; slot < end; slot++)
        {
            if (!characters.ContainsKey(slot))
                return slot;
        }
        return null;
    }
}
