using Robust.Shared.Prototypes;
using Robust.Shared.Localization;
using Robust.Shared.Utility;

namespace Content.Shared.Roles;

// CMU14: other ways into a whitelisted job. A player without its own whitelist chain may still take it when they hold
// the whitelist of any job in cmuWhitelistAlternatives, or meet every playtime requirement in cmuWhitelistPlaytimeBypass
// (JobWhitelistManager on the server, JobRequirementsManager on the client).
public sealed partial class JobPrototype
{
    /// <summary>Holding the whitelist of any of these jobs (or their whitelist parents) also unlocks this job.</summary>
    [DataField("cmuWhitelistAlternatives")]
    public List<ProtoId<JobPrototype>> CMUWhitelistAlternatives = new();

    /// <summary>Meeting all of these unlocks this job without any whitelist. Empty means no playtime route.</summary>
    [DataField("cmuWhitelistPlaytimeBypass")]
    public List<JobRequirement> CMUWhitelistPlaytimeBypass = new();

    /// <summary>Shown above the missing playtime when the job is locked: which whitelists would unlock it.</summary>
    [DataField("cmuWhitelistUnlockReason")]
    public LocId? CMUWhitelistUnlockReason;

    public bool CMUHasWhitelistUnlocks => CMUWhitelistAlternatives.Count > 0 || CMUWhitelistPlaytimeBypass.Count > 0;

    /// <summary>
    /// A synthetic job whose body never uses the player's character and that others can unlock: any character may
    /// take it, synthetic or not, since only synthetic-whitelisted players can mark a character synthetic.
    /// </summary>
    public bool CMUAnyCharacter => IsSynthetic && !UsePlayerProfile && CMUHasWhitelistUnlocks;

    /// <summary>Whether every <see cref="CMUWhitelistPlaytimeBypass"/> requirement is met; the reasons for any that are not.</summary>
    public bool CMUPlaytimeBypassMet(IEntityManager entities,
        IPrototypeManager prototypes,
        IReadOnlyDictionary<string, TimeSpan> playTimes,
        out List<FormattedMessage> unmet)
    {
        unmet = new List<FormattedMessage>();
        if (CMUWhitelistPlaytimeBypass.Count == 0)
            return false;

        foreach (var requirement in CMUWhitelistPlaytimeBypass)
        {
            if (!requirement.Check(entities, prototypes, null, playTimes, out var reason))
                unmet.Add(reason);
        }

        return unmet.Count == 0;
    }
}
