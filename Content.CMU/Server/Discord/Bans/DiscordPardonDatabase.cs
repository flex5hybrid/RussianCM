using System.Linq;
using System.Threading.Tasks;
using Content.Server._RuCM.Administration.ModerationRegistry;
using Content.Shared.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Content.Server.Database;

public sealed record CMUPardonRequest(Guid Player, CMUBanEntry Ban, Guid Admin, string AdminNickname, string Reason);

public enum CMUPardonResult
{
    Stale,
    Queued,
    RegistryDisabled,
}

public partial interface IServerDbManager
{
    Task<CMUPardonResult> TryCMUPardonAsync(CMUPardonRequest request);
}

public sealed partial class ServerDbManager
{
    public Task<CMUPardonResult> TryCMUPardonAsync(CMUPardonRequest request) =>
        RunDbCommand(() => _db.TryCMUPardonAsync(request));
}

public abstract partial class ServerDbBase
{
    internal async Task<CMUPardonResult> TryCMUPardonAsync(CMUPardonRequest request)
    {
        await using var guard = await GetDb();
        var db = guard.DbContext;
        var (player, ban, admin, nickname, reason) = request;
        var now = DateTime.UtcNow;
        if (player == admin || !ban.Active(now))
            return CMUPardonResult.Stale;

        RuMCModerationKind kind;
        Guid[] players;
        var channels = ChatType.None;
        if (ban.Type == null)
        {
            var chat = await db.RMCPlayerChatBans.SingleOrDefaultAsync(b => b.Id == ban.Id && b.PlayerId == player);
            if (chat == null || chat.UnbannedAt != null || chat.UnbanningAdminId != null
                || chat.BannedAt != ban.Issued || chat.ExpiresAt != ban.Expires
                || chat.Reason != ban.Reason || chat.Type.ToString() != ban.Scope)
                return CMUPardonResult.Stale;

            kind = RuMCModerationKind.ChatBan;
            players = [player];
            channels = chat.Type;
            chat.UnbannedAt = now;
            chat.UnbanningAdminId = admin;
            chat.CMUUnbanAdminNickname = nickname;
            chat.CMUUnbanReason = reason;
        }
        else
        {
            var current = await db.Ban.Where(b => b.Id == ban.Id && b.Type == ban.Type && !b.Hidden && b.Unban == null)
                .Select(b => new { b.BanTime, b.ExpirationTime, b.Reason, Players = b.Players!.Select(p => p.UserId).ToArray() })
                .SingleOrDefaultAsync();
            if (current == null || current.BanTime != ban.Issued || current.ExpirationTime != ban.Expires
                || current.Reason != ban.Reason || current.Players.Length != ban.PlayerCount
                || !current.Players.Contains(player) || current.Players.Contains(admin))
                return CMUPardonResult.Stale;

            if (ban.Type == BanType.Role)
            {
                var roles = await db.BanRole.Where(r => r.BanId == ban.Id)
                    .OrderBy(r => r.RoleId).Select(r => r.RoleId).ToArrayAsync();
                if (string.Join(", ", roles) != ban.Scope)
                    return CMUPardonResult.Stale;
            }

            kind = ban.Type == BanType.Role ? RuMCModerationKind.RoleBan : RuMCModerationKind.ServerBan;
            players = current.Players;
            db.Unban.Add(new Unban
            {
                BanId = ban.Id, UnbanTime = now, UnbanningAdmin = admin,
                CMUUnbanAdminNickname = nickname, CMUUnbanReason = reason,
            });
        }

        // SaveChanges commits both rows together. The unique BanId and the chat concurrency
        // token ensure only the first moderator can record a pardon, even across instances.
        var queued = QueueModerationRecord(db, new(kind, players, admin, reason, now, null, [],
            Scope: ban.Type == BanType.Role ? ban.Scope : null, ChatChannels: channels,
            AdminNickname: nickname, PardonedBanId: ban.Id));
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            return CMUPardonResult.Stale;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
                                             or SqliteException { SqliteExtendedErrorCode: 2067 })
        {
            return CMUPardonResult.Stale;
        }

        return queued ? CMUPardonResult.Queued : CMUPardonResult.RegistryDisabled;
    }
}
