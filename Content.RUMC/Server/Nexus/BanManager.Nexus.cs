using System.Linq;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared.Database;
using Robust.Shared.Network;

namespace Content.Server.Administration.Managers;

public sealed partial class BanManager
{
    internal static bool NexusBanActive(BanDef ban, DateTimeOffset now)
        => ban.Unban == null && (ban.ExpirationTime == null || ban.ExpirationTime > now);

    public async Task RefreshRoleBanAsync(NetUserId user, int banId)
    {
        if (!_playerManager.TryGetSessionById(user, out _))
            return;

        var updated = await _db.GetBanAsync(banId);
        if (!_playerManager.TryGetSessionById(user, out var session) ||
            !_cachedRoleBans.TryGetValue(session, out var cached))
            return;

        ReplaceNexusRoleBan(cached, user, banId, updated, DateTimeOffset.UtcNow);
        SendRoleBans(session);
    }

    internal static void ReplaceNexusRoleBan(List<BanDef> cached, NetUserId user, int id, BanDef? updated, DateTimeOffset now)
    {
        cached.RemoveAll(entry => entry.Id == id);
        if (updated is { Type: BanType.Role } && updated.Id == id &&
            updated.UserIds.Contains(user) && NexusBanActive(updated, now))
            cached.Add(updated);
    }
}
