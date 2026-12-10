using System.Linq;
using Content.Shared.CCVar;
using Content.Shared.Roles;
using Robust.Shared.Utility;

namespace Content.Client.Players.PlayTimeTracking;

// CMU14: mirrors JobWhitelistManager.CMUIsUnlockedOtherwise on the server, so the lobby shows a job others can unlock
// (Working Joes) as open, or says which whitelists and how much playtime would open it.
public sealed partial class JobRequirementsManager
{
    private bool CMUIsUnlockedOtherwise(JobPrototype job, out FormattedMessage? reason)
    {
        reason = null;
        if (!job.CMUHasWhitelistUnlocks)
            return false;

        if (job.CMUWhitelistAlternatives.Any(alternative => CMUHoldsWhitelist(alternative.Id)))
            return true;

        var unmet = new List<FormattedMessage>();
        if (job.CMUWhitelistPlaytimeBypass.Count > 0 &&
            (!_cfg.GetCVar(CCVars.GameRoleTimers) ||
             job.CMUPlaytimeBypassMet(_entManager, _prototypes, _roles, out unmet)))
        {
            return true;
        }

        var lines = new List<string> { Loc.GetString(job.CMUWhitelistUnlockReason ?? "role-not-whitelisted") };
        lines.AddRange(unmet.Select(message => message.ToMarkup()));
        reason = FormattedMessage.FromMarkupPermissive(string.Join('\n', lines));
        return false;
    }

    /// <summary>
    /// Mirrors the server's CMUHoldsWhitelist: the whitelist itself or one of its parents, without the Boosty
    /// Yautja access IsWhitelistedInternal also counts. The server only lists the pred job for real whitelists.
    /// </summary>
    private bool CMUHoldsWhitelist(string jobId)
    {
        var visited = new HashSet<string>();
        var current = jobId;
        while (visited.Add(current))
        {
            if (_jobWhitelists.Contains(current))
                return true;

            if (!_prototypes.TryIndex<JobPrototype>(current, out var prototype) ||
                prototype.WhitelistParent is not { } parent)
            {
                return false;
            }

            current = parent.Id;
        }

        return false;
    }
}
