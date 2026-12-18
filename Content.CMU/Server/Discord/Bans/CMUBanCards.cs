using System.Linq;
using Content.Server.Database;
using Content.Shared.Database;
using Discord;
using Robust.Shared.Localization;
using static Content.Server._RuCM.Administration.ModerationRegistry.RuMCModerationEmbed;

namespace Content.Server.CMU14.Discord.Bans;

internal sealed record CMUBanCard(Embed Embed, MessageComponent? Buttons = null);

internal sealed class CMUBanCards(ILocalizationManager loc)
{
    internal const string Prefix = "cmu-ban:";
    internal const string Issue = Prefix + "issue";
    internal const string Ckey = Prefix + "ckey";
    internal const string Character = Prefix + "character";
    private const uint Red = 0xED4245;
    private const uint Blue = 0x5865F2;
    private const uint Green = 0x249C72;
    private const uint Amber = 0xECA134;

    private string Text(string key) => loc.GetString("cmu-discord-ban-" + key);
    private string Registry(string key) => loc.GetString("rumc-moderation-registry-" + key);

    private static string Time(DateTime utc) =>
        $"<t:{new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds()}:f>";

    private EmbedBuilder Card(string title, uint color) => new EmbedBuilder()
        .WithColor(new global::Discord.Color(color))
        .WithAuthor("RuCMU  ·  " + Registry("name"))
        .WithTitle(Text(title));

    internal CMUBanCard Panel() => new(
        Card("title", Blue).WithDescription(Text("intro")).WithFooter(Text("privacy")).Build(),
        new ComponentBuilder()
            .WithButton(Text("by-ckey"), Ckey, ButtonStyle.Primary, new Emoji("🔎"))
            .WithButton(Text("by-character"), Character, ButtonStyle.Secondary, new Emoji("👤"))
            .WithButton(Text("issue"), Issue, ButtonStyle.Danger, new Emoji("🛡️")).Build());

    internal Modal Form(string action)
    {
        var issue = action == Issue;
        var character = action == Character;
        var form = new ModalBuilder().WithCustomId(action)
            .WithTitle(Text(issue ? "issue" : character ? "by-character" : "by-ckey"))
            .AddTextInput(Text(character ? "character" : "ckey"), "query",
                placeholder: character ? Text("example") : "FrostPilot",
                minLength: character ? 2 : 1, maxLength: 80, required: true);
        if (issue)
        {
            form.AddTextInput(Text("admin-nickname"), "admin_nickname", placeholder: Text("admin-example"),
                    minLength: 1, maxLength: CMUDiscordBans.NicknameLimit, required: true)
                .AddTextInput(Text("duration"), "duration", placeholder: Text("duration-example"),
                    minLength: 1, maxLength: 16, required: true)
                .AddTextInput(Registry("reason"), "reason", TextInputStyle.Paragraph,
                    placeholder: Text("reason-hint"), minLength: 1, maxLength: 450, required: true);
        }
        return form.Build();
    }

    internal CMUBanCard Notice(string key) =>
        new(Card("title", key == "cancelled" ? Blue : Amber).WithDescription(Text(key)).Build());

    internal CMUBanCard Duplicate(Guid player) => Notice("duplicate") with { Buttons = OpenHistory(player) };

    private MessageComponent OpenHistory(Guid player) => new ComponentBuilder()
        .WithButton(Text("history"), HistoryId(player, 0), ButtonStyle.Secondary).Build();

    internal CMUBanCard Preview(CMUBanDraft draft)
    {
        var duration = draft.Minutes switch
        {
            0 => Registry("permanent"),
            var m when m % 1440 == 0 => $"{m / 1440} {Text("days")}",
            var m when m % 60 == 0 => $"{m / 60} {Text("hours")}",
            var m => $"{m} {Text("minutes")}",
        };
        var card = Card("check", Amber)
            .WithDescription($"**{Registry("reason")}**\n{PlainText(draft.Reason, 1000)}")
            .AddField(Text("ckey"), PlainText(draft.Player.Ckey, 160), true)
            .AddField(Text("length"), duration, true)
            .AddField(Text("last-seen"), Time(draft.Player.LastSeen), true)
            .AddField(Text("admin-nickname"), PlainText(draft.AdminNickname, 80))
            .WithFooter(Text("confirmation-hint")).Build();
        return new(card, new ComponentBuilder()
            .WithButton(Text(draft.Minutes == 0 ? "confirm-permanent" : "confirm"),
                $"{Prefix}yes:{draft.Id:N}", ButtonStyle.Danger)
            .WithButton(Text("cancel"), $"{Prefix}no:{draft.Id:N}", ButtonStyle.Secondary).Build());
    }

    internal CMUBanCard Success(CMUBanDraft draft, BanDef ban) => new(
        Card("success", Green).WithDescription(PlainText(draft.Reason, 1000))
            .AddField(Text("ckey"), PlainText(draft.Player.Ckey, 160), true)
            .AddField(Text("admin-nickname"), PlainText(draft.AdminNickname, 80), true)
            .AddField(Registry("expires"),
                ban.ExpirationTime is { } end ? Time(end.UtcDateTime) : Registry("permanent"), true)
            .WithFooter($"{Registry("server-ban")}  ·  #{ban.Id}").Build(), OpenHistory(draft.Player.Id));

    private static string HistoryId(Guid id, int page) => $"{Prefix}page:{id:N}:{page}";

    internal CMUBanCard Matches(CMUBanPlayer[] matches)
    {
        var card = Card("matches", Blue).WithDescription(Text("choose"));
        var buttons = new ComponentBuilder();
        for (var i = 0; i < Math.Min(CMUBanPage.MaxMatches, matches.Length); i++)
        {
            var match = matches[i];
            var character = match.Character == null ? "" : $"  ·  {PlainText(match.Character, 100)}";
            card.AddField($"{i + 1}. {PlainText(match.Ckey, 100)}{character}",
                $"{Text("last-seen")}  {Time(match.LastSeen)}");
            buttons.WithButton($"{i + 1}", HistoryId(match.Id, 0), ButtonStyle.Secondary, row: i / 5);
        }
        if (matches.Length > CMUBanPage.MaxMatches)
            card.WithFooter(Text("refine"));
        return new(card.Build(), buttons.Build());
    }

    internal CMUBanCard History(Guid id, int page, CMUBanPage history, string? character = null)
    {
        var now = DateTime.UtcNow;
        var entries = history.Entries;
        var active = entries.Any(e => e.Lifted == null && (e.Expires == null || e.Expires > now));
        var card = Card("history", active ? Red : Blue)
            .WithDescription($"**{PlainText(history.Ckey, 160)}**"
                + (character == null ? "" : $"  ·  {PlainText(character, 160)}"))
            .WithFooter($"{Text("page")} {page + 1}  ·  {Text("active-first")}");
        if (entries.Length == 0)
            card.AddField(Registry("name"), Text("empty"));

        foreach (var e in entries)
        {
            var type = Registry(e.Type switch
            {
                BanType.Server => "server-ban",
                BanType.Role => "role-ban",
                _ => "chat-ban",
            });
            var (status, until) = e.Lifted is { } lifted ? ("🔵 " + Text("lifted"), Time(lifted))
                : e.Expires is { } expired && expired <= now ? ("⚪ " + Text("expired"), Time(expired))
                : ("🔴 " + Text("active"), e.Expires is { } end ? Time(end) : Registry("permanent"));
            var scope = e.Scope.Length == 0 ? "" : $"\n{PlainText(e.Scope, 150)}";
            var admin = e.Admin == null ? Registry("system") : PlainText(e.Admin, 100);
            var signature = e.AdminNickname == null ? "" : $"\n{Text("admin-nickname")} · {PlainText(e.AdminNickname, 80)}";
            card.AddField($"{status}  ·  {type} #{e.Id}",
                $"{Time(e.Issued)} → {until}  ·  {Registry("admin")} **{admin}**{signature}{scope}\n{PlainText(e.Reason, 600)}");
        }

        if (page == 0 && !history.More)
            return new(card.Build());
        return new(card.Build(), new ComponentBuilder()
            .WithButton(Text("previous"), HistoryId(id, page - 1), ButtonStyle.Secondary, disabled: page == 0)
            .WithButton(Text("next"), HistoryId(id, page + 1), ButtonStyle.Primary, disabled: !history.More).Build());
    }
}
