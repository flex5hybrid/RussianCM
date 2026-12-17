using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Discord;

namespace Content.DiscordBot.Modules;

internal static partial class NexusForumCards
{
    private static readonly Color Teal = new(0x28A99C);
    private static readonly Color Amber = new(0xE2A344);
    private static readonly Color Slate = new(0x8496AC);
    private static readonly Color Violet = new(0xA48CDE);
    private static readonly Color Blue = new(0x579BD2);

    private static string State(NexusForumEvent line) => line.Status switch
    {
        "Closed" => "Закрыто",
        "Open" or "Claimed" when line.Waiting => "Ждёт ответа",
        "Claimed" => "В работе",
        "Open" => "Свободно",
        _ => "Статус уточняется",
    };

    internal static string Prefix(NexusForumEvent line) => line.Round == 0
        ? FormattableString.Invariant($"Ахелп №{line.Ticket} · Лобби · ")
        : FormattableString.Invariant($"Ахелп №{line.Ticket} · Раунд {line.Round} · ");

    internal static bool Opening(NexusForumEvent line) => line is
        { Kind: "status", Status: "Open", PreviousRound: null, Text: null, AuthorName: null };

    internal static string Title(NexusForumEvent line)
    {
        // A busy conversation alternates wait state on every message. Keep that live detail in
        // the starter and avoid a rate-limited Discord channel rename on every exchange.
        var state = line.Status == "Claimed" ? "В работе" : Opening(line) ? "Ждёт ответа" : State(line);
        var prefix = Prefix(line) + state + " · ";
        return prefix + NexusLabels.SafeText(Redact(line, line.PlayerName), 100 - prefix.Length);
    }

    internal static NexusForumPost Header(NexusForumEvent line, string marker)
    {
        var closed = line.Status == "Closed";
        var owner = Name(line, line.ClaimedBy);
        var status = $"**{State(line)}**";
        if (owner != null && line.Status is "Claimed" or "Closed")
            status += $" · Ответственный — {owner}";
        else if (line.Status == "Open" && line.Waiting)
            status += " · Никто не взял";
        if (line.Acknowledged && !closed && line.Waiting)
            status += "\nПриём подтверждён";

        var round = line.Round == 0 ? "Лобби" : $"Раунд №{line.Round}";
        var card = new EmbedBuilder()
            .WithAuthor($"RuCM Nexus · Ахелп №{line.Ticket} · {round}")
            .WithTitle(Name(line, line.PlayerName) ?? "Игрок")
            .WithColor(closed ? Slate : line.Waiting ? Amber : Teal)
            .WithDescription(status + "\n\nИгрок видит ответы через **«Ответить»**, подтверждение приёма и причину закрытия. " +
                "Обычные сообщения в треде остаются в Discord.")
            .WithTimestamp(line.Timestamp)
            .WithFooter("Обновлено · " + marker)
            .Build();

        var controls = new ComponentBuilder();
        var row = 0;
        if (closed)
            Add(controls, row++, "reopen", "Открыть заново", ButtonStyle.Primary);
        else if (line.Status is "Open" or "Claimed")
        {
            if (line.Status == "Open")
                Add(controls, row, "claim", "Взять", ButtonStyle.Success);
            Add(controls, row, "reply", "Ответить", ButtonStyle.Primary);
            Add(controls, row, "comment", "Для админов");
            if (line.Status == "Claimed")
                Add(controls, row, "close", "Закрыть", ButtonStyle.Danger);

            row++;
            if (line.Status == "Open")
            {
                if (line.Waiting && !line.Acknowledged && !line.Answered)
                    Add(controls, row, "acknowledge", "Взять и подтвердить");
                Add(controls, row, "assign", "Назначить");
            }
            else
            {
                Add(controls, row, "assign", "Передать");
                Add(controls, row, "release", "Освободить");
            }
            row++;
        }

        Add(controls, row, "open", "Карточка");
        Add(controls, row, "player", "Профиль");
        Add(controls, row++, "logs", "События");
        Add(controls, row, "notes", "Заметки");
        Add(controls, row, "penalties", "Наказания");
        return new(card, controls.Build());
    }

    internal static IReadOnlyList<NexusForumPost> Messages(NexusForumEvent line, string marker)
    {
        var author = Name(line, line.AuthorName);
        var owner = Name(line, line.ClaimedBy);
        var (label, color, fallback) = line.Kind switch
        {
            "player" => ("Игрок", Amber, "Игрок открыл обращение."),
            "staff" => ("Ответ игроку", Teal, "Администратор ответил игроку."),
            "comment" => ("Только для админов", Violet, "Добавлен служебный комментарий."),
            "acknowledge" => ("Приём подтверждён", Blue, "Игроку отправлено подтверждение приёма."),
            "status" when line.PreviousRound == 0 => ("Начало раунда", Blue, $"Ахелп из лобби продолжается в раунде №{line.Round}."),
            "status" when line.Status == "Closed" => ("Обращение закрыто", Slate, "Причина закрытия не указана."),
            "status" when line.Status == "Claimed" => ("В работе", Teal,
                owner == null ? "Обращение взято в работу." : $"Ответственный — {owner}"),
            "status" when line.Status == "Open" => (author == null ? "В очереди" : "Возвращено в очередь",
                line.Waiting ? Amber : Blue, line.Waiting ? "Игрок ждёт ответа." : "Обращение свободно."),
            _ => ("Событие", Slate, "Статус обращения обновлён."),
        };
        if (line.Kind == "player")
            author = Name(line, line.PlayerName) ?? author;
        if (author != null)
            label += $" · {author}";

        var raw = Redact(line, line.Text);
        var text = string.IsNullOrWhiteSpace(raw) ? fallback : NexusLabels.SafeText(raw, int.MaxValue - 1, multiline: true);
        var footer = line.Kind switch
        {
            "comment" => "Видно только сотрудникам",
            "staff" => "Ответ доступен игроку",
            "acknowledge" when line.Waiting => "Игрок всё ещё ждёт ответа",
            "acknowledge" => "Подтверждение доступно игроку",
            "status" when line.PreviousRound == 0 => State(line),
            "status" when line.Status == "Closed" && !string.IsNullOrWhiteSpace(raw) => "Игрок видит причину закрытия",
            "status" when line.Status == "Open" => "Можно взять в работу",
            "player" or "status" => State(line),
            _ => "Событие игрового сервера",
        };
        var parts = Split(text).ToArray();
        var result = new List<NexusForumPost>(parts.Length);
        for (var i = 0; i < parts.Length; i++)
        {
            var part = parts.Length == 1 ? "" : $" · {i + 1}/{parts.Length}";
            var card = new EmbedBuilder()
                .WithAuthor(label + part)
                .WithDescription(parts[i])
                .WithColor(color)
                .WithTimestamp(line.Timestamp)
                .WithFooter(footer + " · " + marker + "." + i.ToString(CultureInfo.InvariantCulture))
                .Build();
            result.Add(new(card, i == parts.Length - 1 ? QuickActions(line) : null));
        }
        return result;
    }

    private static MessageComponent? QuickActions(NexusForumEvent line)
    {
        var controls = new ComponentBuilder();
        if (line.Status == "Closed" && line.Kind == "status")
        {
            Add(controls, 0, "open", "Карточка");
            Add(controls, 0, "reopen", "Открыть заново");
        }
        else if (line.Status is not ("Open" or "Claimed"))
            return null;
        else if (line.Kind == "comment")
        {
            Add(controls, 0, "comment", "Для админов");
            Add(controls, 0, "open", "Карточка");
        }
        else if (line.Kind is "player" or "staff" or "acknowledge")
        {
            Add(controls, 0, "reply", "Ответить", ButtonStyle.Primary);
            if (line.Kind == "player" && line.Status == "Open")
                Add(controls, 0, "claim", "Взять", ButtonStyle.Success);
            if (line.Kind == "staff" && line.Status == "Claimed")
                Add(controls, 0, "close", "Закрыть");
            else if (line.Kind == "player")
                Add(controls, 0, "comment", "Для админов");
        }
        else
            return null;
        return controls.Build();
    }

    private static void Add(ComponentBuilder controls, int row, string action, string label,
        ButtonStyle style = ButtonStyle.Secondary) =>
        controls.WithButton(label, "nxfm:" + action, style, row: row);

    private static string? Name(NexusForumEvent line, string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : NexusLabels.SafeText(Redact(line, value), 80);

    private static string Redact(NexusForumEvent line, string? input)
    {
        if (string.IsNullOrEmpty(input))
            return "";
        var text = string.Concat(input.EnumerateRunes()
            .Where(r => Rune.GetUnicodeCategory(r) != UnicodeCategory.Format || r.Value == 0x200D)
            .Select(r => r.ToString()));
        foreach (var key in new[] { line.Cursor, line.Version })
            if (key is { Length: >= 8 })
                text = text.Replace(key, "‹скрыто›", StringComparison.Ordinal);
        return Sensitive().Replace(text, "‹скрыто›");
    }

    // Redact before wrapping so a credential split over two posts cannot slip through.
    [GeneratedRegex(@"(?:https?://)?(?:(?:canary|ptb)\.)?discord(?:app)?\.com/api/(?:v\d+/)?webhooks/\d+/[\w-]+(?:\?\S*)?|"
        + @"\b(?:Bearer\s+|(?:token|authorization|api[_-]?key)\s*[=:]\s*(?:Bearer\s+)?|mfa\.)[\w./+=-]+|"
        + @"\b[\w-]{23,28}\.[\w-]{6}\.[\w-]{25,110}\b|"
        + @"[a-f0-9]{8}-(?:[a-f0-9]{4}-){3}[a-f0-9]{12}|\b[a-f0-9]{32}\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sensitive();

    private static IEnumerable<string> Split(string text)
    {
        const int max = 4096;
        var start = 0;
        if (text.Length > max)
        {
            // Prefer a line/word boundary. Otherwise keep combining marks and emoji sequences together.
            var boundaries = StringInfo.ParseCombiningCharacters(text);
            while (text.Length - start > max)
            {
                var end = start + max;
                var soft = text.LastIndexOf('\n', end - 1, 1024);
                if (soft < 0)
                    soft = text.LastIndexOf(' ', end - 1, 1024);
                if (soft >= 0)
                    end = soft + 1;
                var index = Array.BinarySearch(boundaries, end);
                if (index < 0 && boundaries[~index - 1] > start)
                    end = boundaries[~index - 1];
                else if (char.IsHighSurrogate(text[end - 1]))
                    end--;
                var escape = end;
                while (escape > start && text[escape - 1] == '\\')
                    escape--;
                if (end > start + 1 && (end - escape) % 2 == 1)
                    end--;
                yield return text[start..end];
                start = end;
            }
        }
        yield return text[start..];
    }
}
