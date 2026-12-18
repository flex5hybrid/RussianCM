using System.Linq;
using System.Threading.Tasks;
using Content.Shared.Administration;
using Content.Shared.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

public sealed record CMUBanModerator(Guid Id, string Ckey);

public sealed record CMUBanPlayer(Guid Id, string Ckey, string? Character, DateTime LastSeen, bool AlreadyBanned);

public sealed record CMUBanEntry(int Id, BanType? Type, string? Admin, DateTime Issued, DateTime? Expires,
    DateTime? Lifted, string Reason, string Scope, string? AdminNickname = null,
    string? LiftReason = null, string? LiftNickname = null, string? LiftedBy = null, int PlayerCount = 1)
{
    public bool Active(DateTime now) => Lifted == null && (Expires == null || Expires > now);
}

public sealed record CMUBanPage(string Ckey, CMUBanEntry[] Entries, bool More)
{
    public const int PageSize = 4;
    public const int MaxMatches = 10;
}

public partial interface IServerDbManager
{
    Task<CMUBanModerator?> GetCMUBanModerator(ulong discordId);
    Task<CMUBanPlayer[]> FindCMUBanPlayers(string query, bool character);
    Task<CMUBanPage?> GetCMUBanHistory(Guid player, int page);
}

public sealed partial class ServerDbManager
{
    public Task<CMUBanModerator?> GetCMUBanModerator(ulong discordId) =>
        RunDbCommand(() => _db.GetCMUBanModerator(discordId));

    public Task<CMUBanPlayer[]> FindCMUBanPlayers(string query, bool character) =>
        RunDbCommand(() => _db.FindCMUBanPlayers(query, character));

    public Task<CMUBanPage?> GetCMUBanHistory(Guid player, int page) =>
        RunDbCommand(() => _db.GetCMUBanHistory(player, page));
}

public abstract partial class ServerDbBase
{
    internal async Task<CMUBanModerator?> GetCMUBanModerator(ulong discordId)
    {
        await using var guard = await GetDb();
        var db = guard.DbContext;
        var ban = AdminFlagsHelper.FlagsToNames(AdminFlags.Ban).Single();
        // An individual denial overrides the rank. Host console promotions never grant remote access.
        return await (from link in db.RMCLinkedAccounts
                      join admin in db.Admin on link.PlayerId equals admin.UserId
                      where link.DiscordId == discordId && !admin.Suspended && !admin.Deadminned
                          && !admin.Flags.Any(f => f.Flag == ban && f.Negative)
                          && (admin.Flags.Any(f => f.Flag == ban && !f.Negative)
                              || admin.AdminRank != null && admin.AdminRank.Flags.Any(f => f.Flag == ban))
                      select new CMUBanModerator(admin.UserId, link.Player.LastSeenUserName)).SingleOrDefaultAsync();
    }

    internal async Task<CMUBanPlayer[]> FindCMUBanPlayers(string query, bool character)
    {
        await using var guard = await GetDb();
        var db = guard.DbContext;
        var players = db.Player.AsQueryable();
        if (!character)
        {
            var name = query.ToUpperInvariant();
            players = players.Where(p => p.LastSeenUserName.ToUpper() == name);
        }

        var matches = players.Select(p => new { Player = p, Character = (string?) null });
        if (character)
        {
            IQueryable<Profile> profiles;
            if (db.Database.GetDbConnection() is SqliteConnection sqlite)
            {
                // SQLite's built-in upper() and LIKE only fold ASCII. Keep Cyrillic matching in the query.
                sqlite.CreateFunction<string, string, bool>("cmu_contains",
                    (name, part) => name.Contains(part, StringComparison.OrdinalIgnoreCase), isDeterministic: true);
                profiles = db.Profile.FromSql($"SELECT * FROM profile WHERE cmu_contains(char_name, {query})");
            }
            else
            {
                var upper = query.ToUpperInvariant();
                profiles = db.Profile.Where(p => p.CharacterName.ToUpper().Contains(upper));
            }

            // Match any saved slot, but show an account only once even if multiple slots match.
            var names = profiles.GroupBy(p => p.Preference.UserId)
                .Select(g => new { Id = g.Key, Name = g.Min(p => p.CharacterName) });
            matches = from player in players
                      join name in names on player.UserId equals name.Id
                      select new { Player = player, Character = name.Name };
        }

        var now = DateTime.UtcNow;
        return await matches.OrderByDescending(m => m.Player.LastSeenTime).ThenBy(m => m.Player.UserId)
            .Take(CMUBanPage.MaxMatches + 1)
            .Select(m => new CMUBanPlayer(m.Player.UserId, m.Player.LastSeenUserName, m.Character,
                m.Player.LastSeenTime, db.BanPlayer.Any(bp => bp.UserId == m.Player.UserId
                    && bp.Ban!.Type == BanType.Server && bp.Ban.Unban == null
                    && (bp.Ban.ExpirationTime == null || bp.Ban.ExpirationTime > now))))
            .ToArrayAsync();
    }

    internal async Task<CMUBanPage?> GetCMUBanHistory(Guid player, int page)
    {
        await using var guard = await GetDb();
        var db = guard.DbContext;
        var ckey = await db.Player.Where(p => p.UserId == player).Select(p => p.LastSeenUserName)
            .SingleOrDefaultAsync();
        if (ckey == null)
            return null;

        // Only project moderation fields. Do not follow hardware or network selectors to other players.
        var bans = db.Ban.Where(b => !b.Hidden && b.Players!.Any(p => p.UserId == player))
            .Select(b => new
            {
                b.Id, Type = (BanType?) b.Type, Admin = b.CreatedBy == null ? null : b.CreatedBy.LastSeenUserName,
                Issued = b.BanTime, Expires = b.ExpirationTime,
                Lifted = b.Unban == null ? null : (DateTime?) b.Unban.UnbanTime,
                b.Reason, Channels = ChatType.None, b.CMUAdminNickname,
                LiftReason = b.Unban!.CMUUnbanReason, LiftNickname = b.Unban.CMUUnbanAdminNickname,
                LiftAdmin = b.Unban.UnbanningAdmin, PlayerCount = b.Players!.Count,
            });
        var chat = db.RMCPlayerChatBans.Where(b => b.PlayerId == player)
            .Select(b => new
            {
                b.Id, Type = (BanType?) null, Admin = b.BanningAdmin == null ? null : b.BanningAdmin.LastSeenUserName,
                Issued = b.BannedAt, Expires = b.ExpiresAt, Lifted = b.UnbannedAt,
                b.Reason, Channels = b.Type, CMUAdminNickname = (string?) null,
                LiftReason = b.CMUUnbanReason, LiftNickname = b.CMUUnbanAdminNickname,
                LiftAdmin = b.UnbanningAdminId, PlayerCount = 1,
            });

        var now = DateTime.UtcNow;
        var rows = await bans.Concat(chat)
            .OrderByDescending(b => b.Lifted == null && (b.Expires == null || b.Expires > now))
            .ThenByDescending(b => b.Issued).ThenByDescending(b => b.Id).ThenBy(b => b.Type == null)
            .Skip(checked(page * CMUBanPage.PageSize)).Take(CMUBanPage.PageSize + 1).ToListAsync();
        var roleIds = rows.Where(b => b.Type == BanType.Role).Select(b => b.Id).ToArray();
        var roles = await db.BanRole.Where(r => roleIds.Contains(r.BanId))
            .OrderBy(r => r.RoleId).Select(r => new { r.BanId, r.RoleId }).ToListAsync();
        var admins = rows.Where(b => b.LiftAdmin != null).Select(b => b.LiftAdmin!.Value).Distinct().ToArray();
        var names = await db.Player.Where(p => admins.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.LastSeenUserName);
        var entries = rows.Take(CMUBanPage.PageSize).Select(b => new CMUBanEntry(
            b.Id, b.Type, b.Admin, b.Issued, b.Expires, b.Lifted, b.Reason,
            b.Type == null ? b.Channels.ToString() : string.Join(", ", roles.Where(r => r.BanId == b.Id)
                .Select(r => r.RoleId)), b.CMUAdminNickname, b.LiftReason, b.LiftNickname,
            b.LiftAdmin is { } admin ? names.GetValueOrDefault(admin) : null, b.PlayerCount)).ToArray();
        return new CMUBanPage(ckey, entries, rows.Count > CMUBanPage.PageSize);
    }
}
