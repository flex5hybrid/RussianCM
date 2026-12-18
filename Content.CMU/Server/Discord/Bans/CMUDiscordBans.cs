using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Content.Shared.Database;
using Robust.Shared.Configuration;
using Robust.Shared.Network;

namespace Content.Server.CMU14.Discord.Bans;

[CVarDefs]
public static class CMUDiscordBanCVars
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("discord.cmu_ban_panel", false, CVar.SERVERONLY);
}

internal abstract record CMUModerationDraft(Guid Admin, Guid Target)
{
    public Guid Id { get; } = Guid.NewGuid();
    public DateTime Deadline { get; } = DateTime.UtcNow.AddMinutes(2);
}

internal sealed record CMUBanDraft(Guid Admin, CMUBanPlayer Player, int Minutes, string Reason)
    : CMUModerationDraft(Admin, Player.Id);

internal sealed record CMULiftDraft(string Ckey, CMUPardonRequest Request)
    : CMUModerationDraft(Request.Admin, Request.Player);

// Server and role bans share a sequence. Chat bans have an independent sequence.
internal readonly record struct CMULiftTarget(Guid Player, BanType? Type, int Id, int Page)
{
    public string CustomId => $"{CMUBanCards.Prefix}lift:{Player:N}:{Type?.ToString() ?? "Chat"}:{Id}:{Page}";

    public static bool TryParse(string value, out CMULiftTarget target)
    {
        target = default;
        if (value.Split(':') is not ["cmu-ban", "lift", var player, var kind, var id, var page]
            || !Guid.TryParseExact(player, "N", out var guid) || kind is not ("Server" or "Role" or "Chat")
            || !int.TryParse(id, out var number) || number <= 0
            || !int.TryParse(page, out var index) || index is < 0 or > int.MaxValue / CMUBanPage.PageSize)
            return false;
        target = new(guid, kind switch { "Server" => BanType.Server, "Role" => BanType.Role, _ => null }, number, index);
        return true;
    }
}

/// <summary>Owned by one game bot session. All actions run on the game thread, including continuations.</summary>
internal sealed class CMUDiscordBans(IServerDbManager db, IBanManager bans, CMUBanCards cards, CancellationToken stop)
{
    internal const ulong Guild = 1374886206579408927;
    internal const ulong Channel = 1583270926458552512;
    internal const int NicknameLimit = 32;

    private readonly Dictionary<ulong, CMUModerationDraft> _drafts = new();
    private readonly HashSet<Guid> _processing = new();

    internal static bool InChannel(ulong? guild, ulong? channel) => guild == Guild && channel == Channel;

    internal static bool TryMinutes(string value, out int minutes)
    {
        minutes = 0;
        var text = value.Trim().ToLowerInvariant();
        if (text is "0" or "perm" or "навсегда")
            return true;
        if (text.Length is 0 or > 16)
            return false;
        var multiplier = text[^1] switch
        {
            'm' or 'м' => 1,
            'h' or 'ч' => 60,
            'd' or 'д' => 1440,
            _ => 0,
        };
        if (multiplier != 0)
            text = text[..^1].TrimEnd();
        else
            multiplier = 1;
        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var units)
            || units < 1 || units > int.MaxValue / multiplier)
            return false;
        minutes = units * multiplier;
        return true;
    }

    internal async Task<CMUBanCard> Execute(ulong author, string action, string query = "",
        string duration = "", string reason = "", string adminNickname = "")
    {
        stop.ThrowIfCancellationRequested();
        if (await db.GetCMUBanModerator(author) is not { } moderator)
            return cards.Notice("denied");

        var admin = moderator.Id;
        var lifting = CMULiftTarget.TryParse(action, out var lift);
        if (action == CMUBanCards.Issue || lifting)
        {
            reason = reason.Trim();
            if (reason.Length is 0 or > 450 || reason.Any(c => char.IsControl(c) && c != '\n'))
                return cards.Notice("bad-reason");

            foreach (var (owner, previous) in _drafts)
                if (previous.Deadline <= DateTime.UtcNow)
                    _drafts.Remove(owner);
        }

        if (lifting)
        {
            adminNickname = adminNickname.Trim();
            if (adminNickname.Length is 0 or > NicknameLimit || !adminNickname.Any(char.IsLetterOrDigit)
                || adminNickname.Any(c => c is '@' or '<' or '>' || char.IsControl(c)
                    || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator))
                return cards.Notice("bad-admin");
            if (lift.Player == admin)
                return cards.Notice("self");
            var history = await db.GetCMUBanHistory(lift.Player, lift.Page);
            var entry = history?.Entries.SingleOrDefault(e => e.Type == lift.Type && e.Id == lift.Id);
            if (history == null || entry == null || !entry.Active(DateTime.UtcNow))
                return cards.Stale(lift.Player);
            var draft = new CMULiftDraft(history.Ckey, new(lift.Player, entry, admin, adminNickname, reason));
            _drafts[author] = draft;
            return cards.LiftPreview(draft);
        }

        if (action is CMUBanCards.Issue or CMUBanCards.Ckey or CMUBanCards.Character)
        {
            query = query.Trim();
            var character = action == CMUBanCards.Character;
            if (query.Length is 0 or > 80 || character && query.Length < 2 || query.Any(char.IsControl))
                return cards.Notice("bad-query");

            var players = await db.FindCMUBanPlayers(query, character);
            if (players.Length == 0)
                return cards.Notice("missing");
            if (action != CMUBanCards.Issue)
            {
                return players.Length == 1
                    ? await History(players[0].Id, 0, players[0].Character)
                    : cards.Matches(players);
            }

            if (players.Length != 1)
                return cards.Notice("ambiguous");
            var player = players[0];
            if (player.Id == admin)
                return cards.Notice("self");
            if (player.AlreadyBanned)
                return cards.Duplicate(player.Id);
            if (!TryMinutes(duration, out var minutes))
                return cards.Notice("bad-duration");
            var draft = new CMUBanDraft(admin, player, minutes, reason);
            _drafts[author] = draft;
            return cards.Preview(draft, moderator.Ckey);
        }

        var parts = action.Split(':');
        if (parts is ["cmu-ban", "page", var target, var number]
            && Guid.TryParseExact(target, "N", out var id)
            && int.TryParse(number, out var page) && page is >= 0 and <= int.MaxValue / CMUBanPage.PageSize)
            return await History(id, page);

        if (parts is not ["cmu-ban", "yes" or "no", var token]
            || !_drafts.TryGetValue(author, out var pending) || pending.Admin != admin
            || pending.Id.ToString("N") != token || pending.Deadline <= DateTime.UtcNow)
            return cards.Notice("stale");

        // Consume before the first await. Two clicks must never confirm the same action twice.
        _drafts.Remove(author);
        if (parts[1] == "no")
            return cards.Notice("cancelled");
        if (!_processing.Add(pending.Target))
            return cards.Notice("busy");
        try
        {
            stop.ThrowIfCancellationRequested();
            if (pending is CMULiftDraft pardon)
            {
                var result = await bans.TryCMUPardonAsync(pardon.Request);
                return result == CMUPardonResult.Stale
                    ? cards.Stale(pardon.Target)
                    : cards.LiftSuccess(pardon, result);
            }
            return await Issue((CMUBanDraft) pending, moderator);
        }
        finally
        {
            _processing.Remove(pending.Target);
        }
    }

    private async Task<CMUBanCard> Issue(CMUBanDraft pending, CMUBanModerator moderator)
    {
        var current = await db.FindCMUBanPlayers(pending.Player.Ckey, false);
        if (current.Length != 1 || current[0].Id != pending.Player.Id)
            return cards.Notice("stale");
        if (current[0].AlreadyBanned)
            return cards.Duplicate(pending.Player.Id);

        stop.ThrowIfCancellationRequested();
        var info = new CreateServerBanInfo(pending.Reason);
        info.WithBanningAdmin(new NetUserId(moderator.Id));
        info.AddUser(new NetUserId(pending.Player.Id), pending.Player.Ckey);
        if (pending.Minutes > 0)
            info.WithMinutes(pending.Minutes);
        var saved = await bans.CreateServerBanAsync(info);
        return cards.Success(pending, saved, moderator.Ckey);
    }

    private async Task<CMUBanCard> History(Guid player, int page, string? character = null)
    {
        var history = await db.GetCMUBanHistory(player, page);
        return history == null ? cards.Notice("missing") : cards.History(player, page, history, character);
    }
}
