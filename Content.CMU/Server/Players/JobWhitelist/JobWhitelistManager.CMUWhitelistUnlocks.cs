using Content.Server.Players.PlayTimeTracking;
using Content.Shared.CCVar;
using Content.Shared.Roles;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Server.Players.JobWhitelist;

// CMU14: a whitelisted job can name other whitelists that also unlock it, and playtime that unlocks it without any
// whitelist (JobPrototype.CMUWhitelistAlternatives, CMUWhitelistPlaytimeBypass). IsAllowed falls back to this once the
// job's own whitelist chain has failed.
public sealed partial class JobWhitelistManager
{
    [Dependency] private PlayTimeTrackingManager _cmuPlayTime = default!;
    [Dependency] private IEntityManager _cmuEntities = default!;

    private bool CMUIsUnlockedOtherwise(ICommonSession session, ProtoId<JobPrototype> job)
    {
        if (!_prototypes.TryIndex(job, out var prototype) || !prototype.CMUHasWhitelistUnlocks)
            return false;

        foreach (var alternative in prototype.CMUWhitelistAlternatives)
        {
            if (CMUHoldsWhitelist(session.UserId, alternative))
                return true;
        }

        if (prototype.CMUWhitelistPlaytimeBypass.Count == 0)
            return false;

        // with role timers off every playtime requirement passes, this route included
        if (!_config.GetCVar(CCVars.GameRoleTimers))
            return true;

        return _cmuPlayTime.TryGetTrackerTimes(session, out var times) &&
               prototype.CMUPlaytimeBypassMet(_cmuEntities, _prototypes, times, out _);
    }

    /// <summary>
    /// Whether the player actually holds the whitelist for <paramref name="job"/> or one of its whitelist parents.
    /// Unlike <see cref="IsAllowed"/>, a job that isn't whitelisted at all doesn't count.
    /// </summary>
    private bool CMUHoldsWhitelist(NetUserId player, ProtoId<JobPrototype> job)
    {
        // the pred whitelist can also come from the clan db flags.
        if (job.Id == YautjaHunterJob && HoldsYautjaWhitelist(player))
            return true;

        if (!_whitelists.TryGetValue(player, out var whitelists))
            return false;

        HashSet<ProtoId<JobPrototype>> visited = [];
        var current = job;
        while (visited.Add(current))
        {
            if (whitelists.Contains(current.Id))
                return true;

            if (!_prototypes.TryIndex(current, out var prototype) || prototype.WhitelistParent is not { } parent)
                return false;

            current = parent;
        }

        return false;
    }
}
