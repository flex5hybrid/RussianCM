using System.Threading.Tasks;
using Content.Shared.Roles;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.Players.JobWhitelist;

public sealed partial class JobWhitelistManager
{
    // Same whitelist and live notification as jobwhitelistadd, but report success only after the durable write.
    internal async Task<bool> GrantNexusJobAsync(NetUserId user, ProtoId<JobPrototype> role)
    {
        await _db.AddJobWhitelist(user.UserId, role);
        if (!await _db.IsJobWhitelisted(user.UserId, role))
            return false;

        if (_whitelists.TryGetValue(user, out var grants))
        {
            grants.Add(role.Id);
            if (_player.TryGetSessionById(user, out var session))
                SendJobWhitelist(session);
        }

        return true;
    }
}
