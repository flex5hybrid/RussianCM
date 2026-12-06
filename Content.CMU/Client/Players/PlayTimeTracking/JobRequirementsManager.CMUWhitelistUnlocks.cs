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

        if (job.CMUWhitelistAlternatives.Any(alternative => IsWhitelistedInternal(alternative.Id)))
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
}
