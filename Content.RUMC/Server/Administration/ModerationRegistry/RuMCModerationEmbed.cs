using System.Globalization;
using System.Text;
using Content.Server.Discord;
using Content.Shared.Database;
using Robust.Shared.Localization;

namespace Content.Server._RuCM.Administration.ModerationRegistry;

internal static class RuMCModerationEmbed
{
    private const int FieldValueLimit = 1024;
    private const string OverflowMarker = "\n…";

    public static WebhookPayload Build(
        RuMCModerationRecord record, Guid id, IReadOnlyDictionary<Guid, RuMCModerationAccount> accounts, string server, ILocalizationManager loc)
    {
        string Text(string key) => loc.GetString($"rumc-moderation-registry-{key}");

        var (title, color) = record.Kind switch
        {
            RuMCModerationKind.ServerBan => (Text("server-ban"), 0xED4245),
            RuMCModerationKind.RoleBan => (Text("role-ban"), 0x9B59B6),
            RuMCModerationKind.ChatBan => (Text("chat-ban"), 0x3498DB),
            _ => (Text("warning"), 0xFEE75C),
        };

        // CMU14 Discord Begin
        string EventLabel(string key, string lifted) => record.PardonedBanId == null
            ? Text(key)
            : loc.GetString($"cmu-discord-ban-{lifted}");
        if (record.PardonedBanId is { } banId)
        {
            title = $"{loc.GetString("cmu-discord-ban-lift-success")} · {title} #{banId}";
            color = 0x249C72;
        }
        // CMU14 End

        var players = record.Players.Length == 0
            ? Text("no-account")
            : FormatPlayers(record.Players, accounts, Text("discord-profile"), Text("discord-unlinked"));

        var reason = PlainText(record.Reason, 3500);
        var embed = new WebhookEmbed
        {
            Title = title,
            Color = color,
            Description = $"**{EventLabel("reason", "lift-reason")}**\n{(reason.Length > 0 ? reason : Text("unspecified"))}", // CMU14
            Fields =
            [
                new() { Name = record.Players.Length == 1 ? Text("player") : Text("players"), Value = players, Inline = false },
                // CMU14: use the moderator and timestamp of this event.
                new()
                {
                    Name = EventLabel("admin", "lift-admin"),
                    Value = record.Admin is { } admin ? FormatAccount(admin, accounts) : Text("system"),
                },
                new() { Name = EventLabel("issued", "lift-time"), Value = Timestamp(record.IssuedAt) },
            ],
            Footer = new WebhookEmbedFooter { Text = $"{Text("name")} · {PlainText(server, 150)} · {id:N}" },
        };

        // CMU14: a pardon has no expiration. Keep the actual account separate from the signature.
        if (record.PardonedBanId == null)
        {
            embed.Fields.Add(new()
            {
                Name = Text("expires"),
                Value = record.ExpiresAt is { } expiry ? Timestamp(expiry) : Text("permanent"),
            });
        }

        if (record.AdminNickname is { Length: > 0 } nickname)
        {
            embed.Fields.Add(new()
            {
                Name = loc.GetString("cmu-discord-ban-admin-nickname"),
                Value = PlainText(nickname, 80),
            });
        }

        if (record.Kind == RuMCModerationKind.ChatBan)
        {
            var channels = new List<string>(3);
            if (record.ChatChannels.HasFlag(ChatType.Dead))
                channels.Add(loc.GetString("rmc-chat-bans-dead"));
            if (record.ChatChannels.HasFlag(ChatType.Looc))
                channels.Add(loc.GetString("rmc-chat-bans-looc"));
            if (record.ChatChannels.HasFlag(ChatType.Ooc))
                channels.Add(loc.GetString("rmc-chat-bans-ooc"));

            if (channels.Count > 0)
                embed.Fields.Add(new() { Name = Text("channels"), Value = string.Join(", ", channels) });
        }
        else if (record.Scope is { Length: > 0 } scope)
        {
            embed.Fields.Add(new() { Name = Text("roles"), Value = PlainText(scope, 512) });
        }

        if (record.Severity is { } severity)
        {
            var label = severity switch
            {
                NoteSeverity.Minor => Text("severity-minor"),
                NoteSeverity.Medium => Text("severity-medium"),
                NoteSeverity.High => Text("severity-high"),
                _ => Text("unspecified"),
            };
            embed.Fields.Add(new() { Name = Text("severity"), Value = label });
        }

        if (record.Rounds.Length > 0)
            embed.Fields.Add(new() { Name = Text("rounds"), Value = Truncate(string.Join(", ", record.Rounds), 200) });

        return new WebhookPayload
        {
            Username = Text("name"),
            Embeds = [embed],
            AllowedMentions = new WebhookMentions(),
        };
    }

    private static string FormatPlayers(
        Guid[] players, IReadOnlyDictionary<Guid, RuMCModerationAccount> accounts, string profileLabel, string unlinked)
    {
        var text = new StringBuilder();
        for (var index = 0; index < players.Length; index++)
        {
            var player = players[index];
            var discord = unlinked;
            if (accounts.TryGetValue(player, out var account) && account.DiscordId is > 0)
            {
                var discordId = account.DiscordId.Value.ToString(CultureInfo.InvariantCulture);
                discord = $"[{profileLabel}](https://discord.com/users/{discordId})";
            }

            var row = $"{FormatAccount(player, accounts)} · {discord}";
            // Account for the row separator and reserve the complete overflow marker when more rows follow.
            var separatorLength = text.Length == 0 ? 0 : 1;
            var overflowLength = index < players.Length - 1 ? OverflowMarker.Length : 0;
            if (text.Length + separatorLength + row.Length + overflowLength > FieldValueLimit)
                return text.Append(OverflowMarker).ToString();

            if (text.Length > 0)
                text.Append('\n');

            text.Append(row);
        }

        return text.ToString();
    }

    private static string FormatAccount(Guid id, IReadOnlyDictionary<Guid, RuMCModerationAccount> accounts) =>
        accounts.TryGetValue(id, out var account) ? $"{PlainText(account.Name, 160)} ({id})" : id.ToString();

    private static string Timestamp(DateTime time) =>
        $"<t:{new DateTimeOffset(time, TimeSpan.Zero).ToUnixTimeSeconds()}:f>";

    private static string Truncate(string text, int limit)
    {
        if (text.Length <= limit)
            return text;

        var length = limit - 1;
        if (char.IsHighSurrogate(text[length - 1]) || text[length - 1] == '\\')
            length--;
        return text[..length] + "…";
    }

    internal static string PlainText(string text, int limit) // CMU14: shared with private Discord ban cards.
    {
        var escaped = new StringBuilder();
        foreach (var character in text.Trim())
        {
            if (char.IsControl(character) && character != '\n')
                continue;

            if (character is '\\' or '*' or '_' or '~' or '`' or '|' or '<' or '>' or '[' or ']' or '#' or '-')
                escaped.Append('\\');

            escaped.Append(character);
            if (escaped.Length > limit)
                break;
        }

        // A cut right before a low surrogate may make the builder end with an incomplete Unicode character.
        if (escaped.Length > 0 && char.IsHighSurrogate(escaped[^1]))
            escaped.Length--;

        return Truncate(escaped.ToString(), limit);
    }
}
