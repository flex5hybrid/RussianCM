using System.Threading.Tasks;
using Content.Server._RMC14.Admin;
using Content.Server.Database;
using Content.Shared.Database;
using Robust.Shared.Enums;
using Robust.Shared.Network;

namespace Content.Server.Administration.Managers;

public sealed partial class BanManager
{
    [Dependency] private RMCChatBansManager _cmuChatBans = default!;

    public async Task<CMUPardonResult> TryCMUPardonAsync(CMUPardonRequest request)
    {
        var result = await _db.TryCMUPardonAsync(request);
        if (result == CMUPardonResult.Stale)
            return result;

        if (request.Ban.Type == null)
            _cmuChatBans.RemoveCMUChatBan(new NetUserId(request.Player), request.Ban.Id);
        else if (request.Ban.Type == BanType.Role)
        {
            foreach (var (session, bans) in _cachedRoleBans)
            {
                // Disconnected sessions stay in this cache until round restart.
                if (bans.RemoveAll(ban => ban.Id == request.Ban.Id) > 0 && session.Status != SessionStatus.Disconnected)
                    SendRoleBans(session);
            }
        }

        return result;
    }
}
