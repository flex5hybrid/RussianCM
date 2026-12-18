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

    internal CMUBanCard Stale(Guid player) => Notice("lift-stale") with { Buttons = OpenHistory(player) };

    // Capture translations on the game thread. The socket callback only supplies the selected ban.
    internal Func<CMULiftTarget, Modal> LiftForm()
    {
        var title = Text("lift");
        var nickname = Text("admin-nickname");
        var example = Text("admin-example");
        var reason = Text("lift-reason");
        var hint = Text("lift-hint");
        return target => new ModalBuilder().WithCustomId(target.CustomId).WithTitle($"{title} #{target.Id}")
            .AddTextInput(nickname, "admin_nickname", placeholder: example,
                minLength: 1, maxLength: CMUDiscordBans.NicknameLimit, required: true)
            .AddTextInput(reason, "reason", TextInputStyle.Paragraph, placeholder: hint,
                minLength: 1, maxLength: 450, required: true).Build();
    }

    private string BanLabel(CMUBanEntry entry) => Registry(entry.Type switch
    {
        BanType.Server => "server-ban",
        BanType.Role => "role-ban",
        _ => "chat-ban",
    }) + $" #{entry.Id}";

    private EmbedBuilder LiftCard(CMULiftDraft draft, string title, uint color)
    {
        var request = draft.Request;
        var ban = request.Ban;
        var scope = ban.Scope.Length == 0 ? "" : $"  ·  {PlainText(ban.Scope, 500)}";
        return Card(title, color)
            .WithDescription($"**{BanLabel(ban)}**{scope}\n{Time(ban.Issued)}  ·  {PlainText(ban.Reason, 900)}")
            .AddField(Text("ckey"), PlainText(draft.Ckey, 160), true)
            .AddField(Text("admin-nickname"), PlainText(request.AdminNickname, 80), true)
            .AddField(Text("lift-reason"), PlainText(request.Reason, 1000));
    }

    internal CMUBanCard LiftPreview(CMULiftDraft draft)
    {
        var card = LiftCard(draft, "lift-check", Amber).WithFooter(Text("lift-deadline"));
        if (draft.Request.Ban.PlayerCount > 1)
            card.AddField(Text("lift-shared"), $"{Registry("players")} · {draft.Request.Ban.PlayerCount}");
        return new(card.Build(), Confirmation(draft, "lift-confirm", ButtonStyle.Success));
    }

    internal CMUBanCard LiftSuccess(CMULiftDraft draft, CMUPardonResult result) => new(
        LiftCard(draft, "lift-success", Green)
            .WithFooter(Text(result == CMUPardonResult.Queued ? "lift-queued" : "lift-no-registry")).Build(),
        OpenHistory(draft.Target));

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
        return new(card, Confirmation(draft, draft.Minutes == 0 ? "confirm-permanent" : "confirm", ButtonStyle.Danger));
    }

    private MessageComponent Confirmation(CMUModerationDraft draft, string label, ButtonStyle style) =>
        new ComponentBuilder().WithButton(Text(label), $"{Prefix}yes:{draft.Id:N}", style)
            .WithButton(Text("cancel"), $"{Prefix}no:{draft.Id:N}", ButtonStyle.Secondary).Build();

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
        var active = entries.Any(e => e.Active(now));
        var buttons = new ComponentBuilder();
        var card = Card("history", active ? Red : Blue)
            .WithDescription($"**{PlainText(history.Ckey, 160)}**"
                + (character == null ? "" : $"  ·  {PlainText(character, 160)}"))
            .WithFooter($"{Text("page")} {page + 1}  ·  {Text("active-first")}");
        if (entries.Length == 0)
            card.AddField(Registry("name"), Text("empty"));

        foreach (var e in entries)
        {
            if (e.Active(now))
            {
                var target = new CMULiftTarget(id, e.Type, e.Id, page);
                var label = Text(e.Type switch
                {
                    BanType.Server => "lift-server",
                    BanType.Role => "lift-role",
                    _ => "lift-chat",
                });
                buttons.WithButton($"{label} #{e.Id}", target.CustomId, ButtonStyle.Secondary);
            }
            var (status, until) = e.Lifted is { } lifted ? ("🔵 " + Text("lifted"), Time(lifted))
                : e.Expires is { } expired && expired <= now ? ("⚪ " + Text("expired"), Time(expired))
                : ("🔴 " + Text("active"), e.Expires is { } end ? Time(end) : Registry("permanent"));
            var scope = e.Scope.Length == 0 ? "" : $"\n{PlainText(e.Scope, 100)}";
            var admin = e.Admin == null ? Registry("system") : PlainText(e.Admin, 70);
            var signature = e.AdminNickname == null ? "" : $"\n{Text("admin-nickname")} · {PlainText(e.AdminNickname, 80)}";
            var details = $"{Time(e.Issued)} → {until}  ·  {Registry("admin")} **{admin}**{signature}{scope}";
            details += $"\n{PlainText(e.Reason, e.Lifted == null ? 600 : 200)}";
            if (e.Lifted != null)
            {
                var by = e.LiftedBy == null ? Registry("system") : PlainText(e.LiftedBy, 70);
                details += $"\n{Text("lift-admin")} **{by}**";
                if (e.LiftNickname != null)
                    details += $"  ·  {PlainText(e.LiftNickname, 80)}";
                if (e.LiftReason != null)
                    details += $"\n{Text("lift-reason")} · {PlainText(e.LiftReason, 240)}";
            }
            card.AddField($"{status}  ·  {BanLabel(e)}", details);
        }

        if (page == 0 && !history.More)
            return new(card.Build(), active ? buttons.Build() : null);
        var row = active ? 1 : 0;
        return new(card.Build(), buttons
            .WithButton(Text("previous"), HistoryId(id, page - 1), ButtonStyle.Secondary, disabled: page == 0, row: row)
            .WithButton(Text("next"), HistoryId(id, page + 1), ButtonStyle.Primary, disabled: !history.More, row: row).Build());
    }
}
