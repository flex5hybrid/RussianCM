using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Administration.Managers;
using Content.Server.Database;
using Robust.Shared.Configuration;
using Robust.Shared.Network;

namespace Content.Server.CMU14.Discord.Bans;

[CVarDefs]
public static class CMUDiscordBanCVars
{
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("discord.cmu_ban_panel", false, CVar.SERVERONLY);
}

internal sealed record CMUBanDraft(Guid Id, Guid Admin, string AdminNickname, CMUBanPlayer Player,
    int Minutes, string Reason, DateTime Deadline);

/// <summary>Owned by one game bot session. All actions run on the game thread, including continuations.</summary>
internal sealed class CMUDiscordBans(IServerDbManager db, IBanManager bans, CMUBanCards cards, CancellationToken stop)
{
    internal const ulong Guild = 1374886206579408927;
    internal const ulong Channel = 1583270926458552512;
    internal const int NicknameLimit = 32;

    private readonly Dictionary<ulong, CMUBanDraft> _drafts = new();
    private readonly HashSet<Guid> _issuing = new();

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
        if (await db.GetCMUBanModerator(author) is not { } admin)
            return cards.Notice("denied");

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
            adminNickname = adminNickname.Trim();
            if (adminNickname.Length is 0 or > NicknameLimit || !adminNickname.Any(char.IsLetterOrDigit)
                || adminNickname.Any(c => c is '@' or '<' or '>' || char.IsControl(c)
                    || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.LineSeparator
                        or UnicodeCategory.ParagraphSeparator))
                return cards.Notice("bad-admin");
            if (!TryMinutes(duration, out var minutes))
                return cards.Notice("bad-duration");
            reason = reason.Trim();
            if (reason.Length is 0 or > 450 || reason.Any(c => char.IsControl(c) && c != '\n'))
                return cards.Notice("bad-reason");

            var now = DateTime.UtcNow;
            foreach (var (owner, previous) in _drafts)
                if (previous.Deadline <= now)
                    _drafts.Remove(owner);
            var draft = new CMUBanDraft(Guid.NewGuid(), admin, adminNickname, player, minutes, reason, now.AddMinutes(2));
            _drafts[author] = draft;
            return cards.Preview(draft);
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

        // Consume before the first await. Two clicks must never create two bans.
        _drafts.Remove(author);
        if (parts[1] == "no")
            return cards.Notice("cancelled");
        if (!_issuing.Add(pending.Player.Id))
            return cards.Notice("busy");
        try
        {
            var current = await db.FindCMUBanPlayers(pending.Player.Ckey, false);
            if (current.Length != 1 || current[0].Id != pending.Player.Id)
                return cards.Notice("stale");
            if (current[0].AlreadyBanned)
                return cards.Duplicate(pending.Player.Id);

            stop.ThrowIfCancellationRequested();
            var info = new CreateServerBanInfo(pending.Reason, pending.AdminNickname);
            info.WithBanningAdmin(new NetUserId(admin));
            info.AddUser(new NetUserId(pending.Player.Id), pending.Player.Ckey);
            if (pending.Minutes > 0)
                info.WithMinutes(pending.Minutes);
            var saved = await bans.CreateServerBanAsync(info);
            return cards.Success(pending, saved);
        }
        finally
        {
            _issuing.Remove(pending.Player.Id);
        }
    }

    private async Task<CMUBanCard> History(Guid player, int page, string? character = null)
    {
        var history = await db.GetCMUBanHistory(player, page);
        return history == null ? cards.Notice("missing") : cards.History(player, page, history, character);
    }
}
