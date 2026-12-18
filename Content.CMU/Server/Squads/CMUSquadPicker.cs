namespace Content.Server.CMU14.Squads;

public enum CMUSquadPickRole
{
    /// <summary>
    /// Plain riflemen, who fill out the squads.
    /// </summary>
    Rifleman,

    /// <summary>
    /// Squad sergeants: one per squad.
    /// </summary>
    SquadLeader,

    /// <summary>
    /// Every other squad role (corpsman, SAR, combat tech, RTO, weapons specialist...): spread evenly.
    /// </summary>
    Specialist,
}

/// <summary>
/// A squad a GOVFOR/OPFOR member could join, as it stands right now.
/// </summary>
/// <param name="Id">The squad prototype.</param>
/// <param name="Members">Everyone in the squad.</param>
/// <param name="RoleCount">How many of the joining member's job the squad already has.</param>
/// <param name="LedBySquadLeader">Whether the squad is already led by someone holding a squad leader job.</param>
public readonly record struct CMUSquadPickCandidate(string Id, int Members, int RoleCount, bool LedBySquadLeader);

/// <summary>
/// Picks the regular squad a GOVFOR/OPFOR member joins, honoring their squad preference where it does not
/// break the platoon's organization. The Foxtrot (FOB) opt-in is handled before this and always wins.
/// <list type="number">
/// <item>Squad leaders and specialists go to their preferred squad only if it is one the balance would
/// allow: for squad leaders a squad not already led by one, for specialists a squad with the fewest of
/// their role. So every squad still gets one of each before any squad gets a second.</item>
/// <item>Riflemen go to their preferred squad unless it would end up with more than
/// <see cref="MaxRiflemenAboveFewest"/> riflemen above the squad with the fewest.</item>
/// <item>Otherwise: squad leaders to a squad without one, riflemen to the squad with the fewest people,
/// specialists to the squad with the fewest of their role. Ties go to the squad with the fewest people,
/// then to the first squad in order.</item>
/// </list>
/// </summary>
public static class CMUSquadPicker
{
    public const int MaxRiflemenAboveFewest = 2;

    public static string? Pick(IReadOnlyList<CMUSquadPickCandidate> squads, CMUSquadPickRole role, string? preferred)
    {
        if (squads.Count == 0)
            return null;

        if (preferred != null)
        {
            for (var i = 0; i < squads.Count; i++)
            {
                if (squads[i].Id == preferred && PreferenceFits(squads, role, i))
                    return preferred;
            }
        }

        return Balanced(squads, role);
    }

    /// <summary>
    /// Whether joining the squad at <paramref name="index"/> keeps the platoon organized.
    /// </summary>
    public static bool PreferenceFits(IReadOnlyList<CMUSquadPickCandidate> squads, CMUSquadPickRole role, int index)
    {
        if (role == CMUSquadPickRole.Rifleman)
        {
            var after = squads[index].RoleCount + 1;
            var fewest = after;
            for (var i = 0; i < squads.Count; i++)
            {
                if (i != index && squads[i].RoleCount < fewest)
                    fewest = squads[i].RoleCount;
            }

            return after - fewest <= MaxRiflemenAboveFewest;
        }

        var best = int.MaxValue;
        foreach (var squad in squads)
            best = Math.Min(best, Primary(squad, role));

        return Primary(squads[index], role) == best;
    }

    private static string Balanced(IReadOnlyList<CMUSquadPickCandidate> squads, CMUSquadPickRole role)
    {
        var best = squads[0];
        var bestPrimary = Primary(best, role);
        for (var i = 1; i < squads.Count; i++)
        {
            var squad = squads[i];
            var primary = Primary(squad, role);
            if (primary < bestPrimary || (primary == bestPrimary && squad.Members < best.Members))
            {
                best = squad;
                bestPrimary = primary;
            }
        }

        return best.Id;
    }

    private static int Primary(CMUSquadPickCandidate squad, CMUSquadPickRole role)
    {
        return role switch
        {
            CMUSquadPickRole.SquadLeader => squad.LedBySquadLeader ? 1 : 0,
            CMUSquadPickRole.Rifleman => 0,
            _ => squad.RoleCount,
        };
    }
}
