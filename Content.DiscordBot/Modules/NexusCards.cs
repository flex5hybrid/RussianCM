using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Discord;

namespace Content.DiscordBot.Modules;

internal static partial class NexusCards
{
    private static readonly Color Blue = new(0x5979CF);
    private static readonly Color Amber = new(0xC98B46);
    private static readonly Color Green = new(0x458C73);

    public static Embed Build(string route, string title, JsonElement data, int page)
    {
        if (data.ValueKind != JsonValueKind.Object)
            throw new JsonException("Nexus view requires an object.");

        var card = new EmbedBuilder().WithTitle(title).WithColor(Blue);
        switch (route)
        {
            case "tickets":
                card.WithDescription($"Раунд **{Number(data, "round")}** · обращений **{Number(data, "total")}**");
                AddRows(card, "Обращения", Items(data, "tickets").Select(TicketRow),
                    Number(data, "total") > 0 ? "На этой странице обращений нет." : "В текущем раунде обращений нет.").WithFooter($"Страница {page}");
                break;
            case "tickets/history":
            case "tickets/self":
                var selected = Property(data, "ticket");
                if (selected.ValueKind != JsonValueKind.Object)
                {
                    card.WithDescription("У игрока нет обращения в текущем раунде.");
                    break;
                }

                card.WithTitle($"Обращение №{Number(selected, "id")}")
                    .WithDescription(TicketRow(selected, includeNumber: false))
                    .WithColor(Text(selected, "status") == "Closed" ? Green : Amber);
                var reason = Text(selected, "closeReason");
                if (reason != null)
                    card.AddField("Причина закрытия", Safe(reason, 240));

                AddRows(card, "Переписка", Items(data, "history").Select(MessageRow),
                    "На этой странице сообщений нет.").WithFooter($"Страница {page} · сначала новые · полный текст через export:true");
                break;
            case "tickets/archive":
                card.WithDescription($"Раунд **{Number(data, "round")}** · обращение **№{Number(data, "ticket")}**");
                AddRows(card, "Архив", Items(data, "entries").Select(MessageRow), "На этой странице записей нет.");
                break;
            case "staff/find":
                AddRows(card, "Аккаунты", Items(data, "players").Select(row =>
                    $"**{Safe(Text(row, "account"), 68)}** · {Timestamp(row, "lastSeen")}"), "Совпадений нет.");
                break;
            case "staff/profile":
                card.WithDescription($"**{Safe(Text(data, "account"), 80)}** · {State(data, "online", "в игре", "вне игры")}")
                    .AddField("Последний вход", Timestamp(data, "lastSeen"), inline: true);
                AddRows(card, "Персонажи", Items(data, "characters").Take(12).Select(row =>
                    $"{Safe(Text(row, "name"), 55)} · {Safe(Text(row, "species"), 24)}"), "Персонажей нет.");
                AddRows(card, "Игровое время", Items(data, "trackers").Take(14).Select(row =>
                    $"{Safe(Text(row, "id"), 44)} · {Duration(Number(row, "seconds"))}"), "На этой странице записей нет.");
                card.WithFooter($"Страница {page}");
                break;
            case "profile/public":
                card.WithDescription(Safe(Text(data, "account"), 80))
                    .AddField("Общее время", Duration(Number(data, "playtimeSeconds")));
                break;
            case "profile/progress":
                card.WithDescription(Safe(Text(data, "role"), 100));
                if (Property(data, "whitelisted").ValueKind == JsonValueKind.True)
                    card.AddField("Допуск", "Роль выдаётся по списку допуска.");
                AddRows(card, "Требования", Items(data, "requirements").Select(row =>
                    $"{State(row, "met", "✓", "○")} {Safe(Text(row, "text"), 160)}"), "Требований по времени нет.");
                break;
            case "rounds/self":
                AddRows(card, "Раунды", Items(data, "rounds").Select(row =>
                    $"**№{Number(row, "round")}** · {Safe(Text(row, "planet"), 42)} · {Safe(Text(row, "preset"), 42)}\n" +
                    $"{Safe(Text(row, "result"), 42)} · {Safe(Text(row, "winner"), 42)} · {Timestamp(row, "started")}"),
                    "На этой странице завершённых раундов нет.").WithFooter($"Страница {page}");
                break;
            case "penalties/self":
            case "staff/penalties":
                AddRows(card, "Записи", Items(data, "penalties").Select(row =>
                    $"**№{Number(row, "id")}** · {BanKind(Text(row, "kind"))} · {PenaltyState(row)}\n" +
                    $"{Safe(Text(row, "reason"), 120)} · до {Timestamp(row, "expirationTime", "бессрочно")}"),
                    "На этой странице наказаний нет.").WithFooter($"Страница {page}");
                if (Uri.TryCreate(Text(data, "appeal"), UriKind.Absolute, out var link) && link.Scheme == "https")
                    card.WithUrl(link.AbsoluteUri);
                break;
            case "staff/notes":
                AddRows(card, "Заметки", Items(data, "notes").Select(row =>
                    $"**№{Number(row, "id")}** · {Safe(Text(row, "author"), 42)} · {Timestamp(row, "createdAt")}\n" +
                    Safe(Text(row, "message"), 120) + (Property(row, "deleted").ValueKind == JsonValueKind.True
                        ? " · в архиве"
                        : $"\nВерсия для правки · `{Text(row, "lastEditedAt") ?? Text(row, "createdAt")}`")),
                    "На этой странице заметок нет.").WithFooter($"Страница {page}");
                break;
            case "staff/logs":
                AddRows(card, "Последние события", Items(data, "records").Take(18).Select(row =>
                    $"**№{Number(row, "id")}** · {Timestamp(row, "date")} · {Safe(Text(row, "type"), 30)}\n" +
                    Safe(Text(row, "message"), 155)), "По выбранному раунду записей нет.");
                if (Property(data, "next").ValueKind == JsonValueKind.Number)
                    card.WithFooter($"Для следующей страницы укажи before:{Number(data, "next")}");
                break;
            case "staff/ticket-metrics":
                var archived = Items(data, "rounds").ToArray();
                var unavailable = Items(data, "unavailable").ToArray();
                if (archived.Length != 0 || unavailable.Length != 0)
                {
                    AddRows(card, "Статистика по раундам", archived.Select(row =>
                        $"**№{Number(row, "round")}** · открыто {Number(row, "opened")} · ответов {Number(row, "answered")} · закрыто {Number(row, "closed")}"),
                        "Архив выбранных раундов недоступен.");
                    if (unavailable.Length != 0)
                        card.AddField("Без архива", string.Join(", ", unavailable.Select(row => row.GetRawText())));
                    if (Property(data, "nextRound").ValueKind == JsonValueKind.Number)
                        card.WithFooter($"Продолжить с раунда {Number(data, "nextRound")}");
                    break;
                }


                var totals = Property(data, "totals");
                if (totals.ValueKind != JsonValueKind.Object)
                    totals = data;
                foreach (var (key, label) in new[] { ("opened", "Открыто за период"), ("answered", "С ответом"),
                    ("closed", "Закрыто"), ("open", "Сейчас открыто") })
                {
                    if (Property(totals, key).ValueKind == JsonValueKind.Number)
                        card.AddField(label, Number(totals, key).ToString(CultureInfo.InvariantCulture), inline: true);
                }

                var median = Property(totals, "medianFirstResponseSeconds");
                if (median.ValueKind == JsonValueKind.Number && median.TryGetDouble(out var seconds) &&
                    double.IsFinite(seconds) && seconds >= 0)
                    card.AddField("Медиана первого ответа", seconds < 60 ? $"{seconds:0.#} с" : Duration((long) seconds));
                if (card.Fields.Count == 0)
                    card.WithDescription("За выбранный период статистики нет.");
                break;
            default:
                throw new JsonException("Unknown Nexus view.");
        }

        return card.Build();
    }

    public static MessageComponent? BuildComponents(string route, JsonElement data, ulong actor)
    {
        var builder = new ComponentBuilder();
        SelectMenuBuilder menu;
        switch (route)
        {
            case "tickets":
                var roundValue = Property(data, "round");
                if (roundValue.ValueKind != JsonValueKind.Number || !roundValue.TryGetInt32(out var round) ||
                    !Guid.TryParse(Text(data, "instance"), out var instance))
                    return null;
                menu = new SelectMenuBuilder($"nexus:ticket:{actor}:{round}:{instance:N}", placeholder: "Открыть обращение");
                foreach (var item in Items(data, "tickets").Take(25))
                {
                    var id = Number(item, "id");
                    if (id > 0)
                        menu.AddOption(Label($"№{id} · {Text(item, "playerName")}"), id.ToString(CultureInfo.InvariantCulture),
                            Label(TicketState(Text(item, "status"))));
                }
                break;
            case "staff/find":
                menu = new SelectMenuBuilder($"nexus:profile:{actor}", placeholder: "Открыть служебный профиль");
                foreach (var item in Items(data, "players").Take(25))
                {
                    if (Guid.TryParse(Text(item, "id") ?? Text(item, "player"), out var target))
                        menu.AddOption(Label(Text(item, "account")), target.ToString("D"));
                }
                break;
            case "staff/profile":
                var player = Text(data, "player");
                if (!Guid.TryParse(player, out var idPlayer))
                    return null;
                return builder
                    .WithButton("Заметки", $"nexus:notes:{actor}:{idPlayer:N}", ButtonStyle.Secondary)
                    .WithButton("Наказания", $"nexus:penalties:{actor}:{idPlayer:N}", ButtonStyle.Secondary)
                    .Build();
            default:
                return null;
        }

        return menu.Options is { Count: > 0 } ? builder.WithSelectMenu(menu).Build() : null;
    }

    public static string TranscriptExport(JsonElement data)
    {
        var output = new StringBuilder();
        foreach (var row in Items(data, "history"))
        {
            var staff = Property(row, "adminOnly").ValueKind == JsonValueKind.True ? " · служебное" : "";
            output.AppendLine($"{Text(row, "sentAt")}{staff}");
            output.AppendLine(GameMarkup().Replace(Text(row, "text") ?? "", ""));
            output.AppendLine();
        }

        return output.ToString();
    }

    public static string LogExport(JsonElement data)
    {
        var output = new StringBuilder();
        foreach (var row in Items(data, "records"))
            output.AppendLine($"{Number(row, "id")} · {Text(row, "date")} · {Text(row, "type")} · {Text(row, "message")}");
        return output.ToString();
    }

    public static JsonElement Property(JsonElement entry, string name)
    {
        if (entry.ValueKind == JsonValueKind.Object)
            foreach (var property in entry.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return property.Value;

        return default;
    }

    public static string? Text(JsonElement entry, string name)
    {
        var value = Property(entry, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    }

    private static IEnumerable<JsonElement> Items(JsonElement entry, string name)
    {
        var node = Property(entry, name);
        return node.ValueKind == JsonValueKind.Array ? node.EnumerateArray() : Enumerable.Empty<JsonElement>();
    }

    private static long Number(JsonElement entry, string name)
    {
        var value = Property(entry, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : 0;
    }

    private static string Timestamp(JsonElement entry, string property, string fallback = "—")
        => DateTimeOffset.TryParse(Text(entry, property), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? $"<t:{date.ToUnixTimeSeconds()}:f>" : fallback;

    private static string State(JsonElement entry, string name, string yes, string no) =>
        Property(entry, name).ValueKind == JsonValueKind.True ? yes : no;

    private static string TicketRow(JsonElement item) => TicketRow(item, includeNumber: true);

    private static string TicketRow(JsonElement item, bool includeNumber)
    {
        var prefix = includeNumber ? $"**№{Number(item, "id")}** · " : "";
        var owner = Text(item, "claimedByName");
        return $"{prefix}{Safe(Text(item, "playerName"), 55)} · **{TicketState(Text(item, "status"))}**" +
               (owner == null ? "" : $" · {Safe(owner, 42)}");
    }

    private static string TicketState(string? status) => status switch
    {
        "Open" => "открыто",
        "Claimed" => "в работе",
        "Closed" => "закрыто",
        _ => "статус неизвестен",
    };

    private static string MessageRow(JsonElement item)
    {
        var line = GameMarkup().Replace(Text(item, "text") ?? "", "");
        var staff = Property(item, "adminOnly").ValueKind == JsonValueKind.True ||
                    Property(item, "staffOnly").ValueKind == JsonValueKind.True;
        return $"{(staff ? "**Служебное** · " : "")}{Timestamp(item, "sentAt", Timestamp(item, "timestamp"))}\n" + Safe(line, 185);
    }

    private static string PenaltyState(JsonElement item) =>
        State(item, "revoked", "снято", State(item, "active", "действует", "истекло"));

    private static string BanKind(string? value) => value switch
    {
        "Role" => "блокировка роли",
        "Server" => "блокировка сервера",
        _ => "наказание",
    };

    private static string Duration(long seconds)
    {
        var minutes = Math.Max(0, seconds) / 60;
        return $"{minutes / 60} ч {minutes % 60:00} мин";
    }

    private static string Label(string? value) => Clean(value, 42);
    private static string Safe(string? value, int limit) => Format.Sanitize(Clean(value, limit));

    private static string Clean(string? value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "—";

        var text = string.Concat(value.EnumerateRunes().Take(limit)
            .Select(rune => Rune.IsControl(rune) || Rune.IsWhiteSpace(rune) ? " " : rune.ToString())).Trim();
        return text.Length == 0 ? "—" : text;
    }

    private static EmbedBuilder AddRows(EmbedBuilder card, string title, IEnumerable<string> source, string empty)
    {
        var rows = source.Take(25).ToArray();
        if (rows.Length == 0)
            return card.AddField(title, empty);

        var text = new StringBuilder();
        var remaining = 4300;
        var field = title;
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            if (row.Length + 2 > remaining)
            {
                if (text.Length + 36 > 1000)
                {
                    card.AddField(field, text.ToString().TrimEnd());
                    text.Clear();
                    field = $"{title} (продолжение)";
                }
                text.AppendLine($"… ещё {rows.Length - index} в этой выборке.");
                break;
            }

            if (text.Length + row.Length + 2 > 1000)
            {
                card.AddField(field, text.ToString().TrimEnd());
                text.Clear();
                field = $"{title} (продолжение)";
            }

            text.Append(row).Append("\n\n");
            remaining -= row.Length + 2;
        }

        if (text.Length > 0)
            card.AddField(field, text.ToString().TrimEnd());

        return card;
    }

    [GeneratedRegex(@"(?<!\\)\[/?(?:bold|italic|color|font|url|size|head|mono|bgcolor)(?:=[^\]\r\n]{0,160})?\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GameMarkup();
}
