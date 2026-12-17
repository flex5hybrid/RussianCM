using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Discord;
using static Content.DiscordBot.Modules.NexusLabels;

namespace Content.DiscordBot.Modules;

internal static partial class NexusCards
{
    private static readonly Color Teal = new(0x28A99C);
    private static readonly Color Amber = new(0xE2A344);
    private static readonly Color Slate = new(0x8496AC);

    public static Embed Build(string route, string title, JsonElement data, int page)
    {
        if (data.ValueKind != JsonValueKind.Object)
            throw new JsonException("Nexus view requires an object.");

        var card = new EmbedBuilder().WithTitle(SafeText(title, 140)).WithColor(Teal);
        var section = route switch
        {
            "tickets" or "tickets/history" or "tickets/archive" => "Очередь помощи",
            "staff/find" or "staff/profile" => "Служебный профиль",
            "staff/notes" or "staff/penalties" => "Модерация",
            "staff/logs" or "staff/ticket-metrics" => "Дежурство",
            "profile/public" => "Публичный профиль",
            "profile/progress" or "profile/roles" => "Доступ к ролям",
            _ => "Личный профиль",
        };
        card.WithAuthor($"RuCM Nexus · {section}");

        switch (route)
        {
            case "tickets":
                card.WithDescription($"Раунд **№{Number(data, "round")}** · Всего **{Number(data, "total")}** · Стр. {page}");
                foreach (var ticket in Items(data, "tickets").Take(6))
                {
                    if (Waiting(ticket))
                        card.WithColor(Amber);

                    var state = TicketState(ticket, personal: false);
                    if (Text(ticket, "preview") is { Length: > 0 } preview)
                        state = $"{SafeText(preview, 100)}\n{state}";
                    card.AddField($"№{Number(ticket, "id")} · {SafeText(Text(ticket, "playerName"), 64)}", state);
                }
                if (card.Fields.Count == 0)
                    card.AddField("Обращений нет", page == 1
                        ? "Выбери другую группу или обнови очередь позже."
                        : "Вернись на предыдущую страницу.");
                break;

            case "tickets/history":
            case "tickets/self":
            case "tickets/archive":
                Conversation(card, data, page, route);
                break;

            case "staff/find":
                var matches = Items(data, "players").Take(5).Select(row =>
                    $"**{SafeText(Text(row, "account"), 68)}**" +
                    (Stamp(row, "lastSeen", "R") is { } seen ? $" · в игре {seen}" : "")).ToArray();
                card.WithDescription(matches.Length == 0
                    ? "Совпадений нет. Проверь написание имени или попробуй другой способ поиска."
                    : string.Join("\n\n", matches));
                if (matches.Length > 0)
                    card.WithFooter($"Выбери игрока в списке · Стр. {page}");
                break;

            case "staff/profile":
                StaffProfile(card, data, page);
                break;

            case "profile/public":
                card.WithTitle(SafeText(Text(data, "account"), 80))
                    .WithDescription(Property(data, "playtimeSeconds").ValueKind == JsonValueKind.Number
                        ? $"**{Duration(Number(data, "playtimeSeconds"))}** в игре"
                        : "Общее время ещё не записано.");
                break;

            case "profile/roles":
                var roles = Items(data, "roles").Take(5).Select(role =>
                    $"**{SafeText(Text(role, "name"), 92)}**" + (Flag(role, "whitelisted") ? " · нужен допуск" : "")).ToArray();
                card.WithDescription(roles.Length == 0
                    ? "В этом списке пока нет ролей с требованиями по времени."
                    : string.Join("\n\n", roles));
                if (roles.Length > 0)
                    card.WithFooter($"Выбери роль для проверки · Стр. {page}");
                break;

            case "profile/progress":
                Progress(card, data);
                break;

            case "rounds/self":
                foreach (var entry in Items(data, "rounds").Take(5))
                    card.AddField($"№{Number(entry, "round")} · {Planet(Text(entry, "planet"))}", RoundSummary(entry));
                FinishPage(card, page, "Здесь появятся завершённые раунды с твоим участием.");
                break;

            case "penalties/self":
            case "staff/penalties":
                if (route == "staff/penalties")
                    Target(card, data);
                foreach (var entry in Items(data, "penalties").Take(5))
                    Penalty(card, entry);
                FinishPage(card, page, "В истории нет наказаний.");
                break;

            case "staff/notes":
                Target(card, data);
                foreach (var note in Items(data, "notes").Take(5))
                {
                    var state = Flag(note, "deleted") ? " · В архиве" : "";
                    var kind = Text(note, "kind") switch
                    {
                        "Watchlist" => "Наблюдение",
                        "Message" => "Сообщение",
                        "Ban" => "Блокировка",
                        "Note" => "Заметка",
                        _ => "Запись",
                    };
                    var date = Stamp(note, "createdAt");
                    var updated = Stamp(note, "lastEditedAt", "R");
                    card.AddField($"{kind} №{Number(note, "id")} · {SafeText(Text(note, "author"), 64)}{state}",
                        SafeText(Text(note, "message"), 500) + (date == null ? "" : $"\n{date}") +
                        (updated == null ? "" : $" · изменено {updated}"));
                }
                FinishPage(card, page, "У игрока ещё нет служебных заметок.");
                break;

            case "staff/logs":
                if (Number(data, "round") > 0)
                    card.WithDescription($"Раунд **№{Number(data, "round")}**");
                foreach (var row in Items(data, "records").Take(5))
                {
                    var type = LogType(Text(row, "typeName") ?? Text(row, "type"));
                    var time = Stamp(row, "date", "T");
                    card.AddField($"{type} · №{Number(row, "id")}",
                        (time == null ? "" : $"{time} · ") + SafeText(Text(row, "message"), 450));
                }
                if (card.Fields.Count == 0)
                    card.AddField("Нет событий", "Проверь раунд и условия поиска.");
                else
                    card.WithFooter("Сначала новые");
                break;

            case "staff/ticket-metrics":
                Metrics(card, data);
                break;

            default:
                throw new JsonException("Unknown Nexus view.");
        }

        return card.Build();
    }

    private static bool Waiting(JsonElement ticket) =>
        Text(ticket, "status") is "Open" or "Claimed" && Property(ticket, "answered").ValueKind == JsonValueKind.False;

    private static string TicketState(JsonElement ticket, bool personal)
    {
        var status = Text(ticket, "status");
        var closed = status == "Closed";
        var state = status switch
        {
            "Closed" => "Закрыто",
            "Claimed" when !personal && Flag(ticket, "claimedByMe") => "У тебя в работе",
            "Claimed" => "В работе",
            "Open" when !personal => "Свободно",
            "Open" => "В очереди",
            _ => "Статус неизвестен",
        };
        var owner = Text(ticket, closed ? "closedByName" : "claimedByName");
        if (!personal && !string.IsNullOrWhiteSpace(owner) && (closed || !Flag(ticket, "claimedByMe")))
            state += $" · {SafeText(owner, 56)}";

        var when = Stamp(ticket, closed ? "closedAt" : "openedAt", "R");
        if (Waiting(ticket))
            state += " · **Без ответа**";
        if (when != null)
            state += closed ? $" · {when}" : $" · открыто {when}";
        return state;
    }

    private static void Conversation(EmbedBuilder card, JsonElement data, int page, string route)
    {
        var archive = route == "tickets/archive";
        var personal = route == "tickets/self";
        var round = Number(data, "round");
        var ticket = Property(data, "ticket");
        if (archive)
        {
            card.WithTitle($"Архив обращения №{Number(data, "ticket")}")
                .WithDescription($"Раунд **№{round}**").WithColor(Slate);
        }
        else
        {
            if (ticket.ValueKind != JsonValueKind.Object)
            {
                card.WithDescription(personal
                    ? "В этом раунде у тебя нет обращения. Напиши администрации в игре, и переписка появится здесь."
                    : "У этого игрока нет обращения в текущем раунде.");
                return;
            }

            var details = personal ? "" : $"**{SafeText(Text(ticket, "playerName"), 64)}** · ";
            if (round > 0)
                details += $"Раунд №{round}\n";
            card.WithTitle($"Обращение №{Number(ticket, "id")}")
                .WithDescription(details + TicketState(ticket, personal))
                .WithColor(Text(ticket, "status") == "Closed" ? Slate : Waiting(ticket) ? Amber : Teal);
            if (Text(ticket, "closeReason") is { Length: > 0 } reason)
                card.AddField("Причина закрытия", SafeText(reason, 800));
        }

        var messages = Items(data, archive ? "entries" : "history")
            .Where(item => !personal || !StaffOnly(item)).Take(archive ? 5 : 4).ToArray();
        foreach (var item in messages)
        {
            var time = Stamp(item, archive ? "timestamp" : "sentAt", "T");
            var body = MessageBody(item);
            card.AddField(MessageLabel(item, ticket), (time == null ? "" : $"{time} · ") + SafeText(body, 810));
        }

        if (messages.Length == 0)
            card.AddField("Переписка", page == 1 ? "Сообщений пока нет." : "Более ранних сообщений нет.");
        card.WithFooter($"Сначала новые · Стр. {page}");
    }

    private static bool StaffOnly(JsonElement item) => Flag(item, "adminOnly") || Flag(item, "staffOnly");

    private static string MessageLabel(JsonElement item, JsonElement ticket)
    {
        if (Text(item, "status") != null)
            return "Статус обращения";
        if (StaffOnly(item))
            return "Служебное · Игрок не видит";
        if (Property(item, "fromMe").ValueKind is JsonValueKind.True or JsonValueKind.False)
            return Flag(item, "fromMe") ? "Ты" : "Администрация";

        if (!Guid.TryParse(Text(item, "author"), out var author))
            return "Сообщение";
        if (author == Guid.Empty)
            return "Событие";
        return Guid.TryParse(Text(ticket, "player") ?? Text(item, "player"), out var player) && author == player
            ? "Игрок" : "Администрация";
    }

    private static string MessageBody(JsonElement item)
    {
        var body = Text(item, "text") ?? "";
        if (Text(item, "status") is { } status)
        {
            return status switch
            {
                "Open" => "Открыто",
                "Claimed" => "В работе · " + Text(item, "claimedBy"),
                "Closed" => string.IsNullOrWhiteSpace(body) ? "Закрыто" : $"Закрыто · {body}",
                _ => "Статус обновлён",
            };
        }

        // Personal messages are already unformatted. Staff lines contain game markup and quick-info links.
        if (Property(item, "fromMe").ValueKind is JsonValueKind.True or JsonValueKind.False)
            return body;

        return PlainText(body).Replace(@"\[", "[").Replace(@"\]", "]").Trim();
    }

    private static void StaffProfile(EmbedBuilder card, JsonElement data, int page)
    {
        var online = Flag(data, "online");
        var status = online ? "**В игре**" : "**Сейчас вне игры**";
        if (Stamp(data, "lastSeen", "R") is { } last)
            status += $" · последний вход {last}";
        card.WithTitle(SafeText(Text(data, "account"), 80)).WithDescription(status)
            .WithColor(online ? Teal : Slate);
        if (Property(data, "overallSeconds").ValueKind == JsonValueKind.Number)
            card.AddField("Общее время", Duration(Number(data, "overallSeconds")));

        var roles = Items(data, "trackers").Where(row => Text(row, "id") != "Overall")
            .Take(2).Select(row =>
                $"{SafeText(Tracker(Text(row, "id"), Text(row, "name")), 56)} · {Duration(Number(row, "seconds"))}")
            .ToArray();
        if (roles.Length > 0)
            card.AddField("Время по ролям", string.Join('\n', roles));

        var people = Items(data, "characters").Take(4).Select(row =>
            $"{SafeText(Text(row, "name"), 66)} · {SafeText(Species(Text(row, "species")), 30)}").ToList();
        if (Property(data, "characters") is { ValueKind: JsonValueKind.Array } all && all.GetArrayLength() > people.Count)
            people.Add($"Ещё {all.GetArrayLength() - people.Count}");
        card.AddField("Персонажи", people.Count == 0 ? "Персонажи ещё не созданы." : string.Join('\n', people));

        var round = Items(data, "rounds").FirstOrDefault();
        if (round.ValueKind == JsonValueKind.Object)
        {
            var heading = page == 1 ? "Последний раунд" : "Раунд";
            card.AddField($"{heading} №{Number(round, "round")} · {Planet(Text(round, "planet"))}", RoundSummary(round));
        }
    }

    private static void Progress(EmbedBuilder card, JsonElement data)
    {
        var requirements = Items(data, "requirements").ToArray();
        var pending = requirements.Where(row => !Flag(row, "met")).ToArray();
        card.WithTitle(SafeText(PlainText(Text(data, "role")), 120));
        if (requirements.Length == 0)
            card.WithDescription("Для этой роли нет требований по времени.");
        else if (pending.Length == 0)
            card.WithDescription("✓ Все требования по времени выполнены.");
        else
        {
            card.WithDescription($"По времени выполнено **{requirements.Length - pending.Length} из {requirements.Length}**")
                .WithColor(Amber);
            var missing = pending.Take(5).Select(row =>
                "• " + (PlainText(Text(row, "text")) is { Length: > 0 } text
                    ? SafeText(text, 175) : Requirement(row)));
            var more = pending.Length > 5 ? $"\nЕщё требований · {pending.Length - 5}" : "";
            card.AddField("Что осталось", string.Join('\n', missing) + more);
        }

        var done = requirements.Where(row => Flag(row, "met") && Number(row, "requiredSeconds") > 0)
            .Take(5).Select(row => "✓ " + Requirement(row)).ToArray();
        if (done.Length > 0)
            card.AddField("Выполнено", string.Join('\n', done));

        if (Flag(data, "whitelisted"))
            card.AddField("Отдельный допуск", "Для выбора роли нужен допуск администрации.");
    }

    private static string Requirement(JsonElement row)
    {
        if (Number(row, "requiredSeconds") <= 0)
            return "Требование по времени пока не выполнено.";

        var scope = PlainText(Text(row, "name"));
        var name = scope.Length > 0 ? SafeText(scope, 74) : "Игровое время";
        var threshold = Flag(row, "inverted") ? "меньше" : "от";
        return $"{name} · {threshold} {Duration(Number(row, "requiredSeconds"))}";
    }

    private static void Target(EmbedBuilder card, JsonElement data)
    {
        if (Text(data, "account") is { } account)
            card.WithDescription($"**{SafeText(account, 80)}** · Всего записей **{Number(data, "total")}**");
    }

    private static void Penalty(EmbedBuilder card, JsonElement entry)
    {
        var revoked = Flag(entry, "revoked");
        var active = !revoked && Flag(entry, "active");
        if (active)
            card.WithColor(Amber);
        var kind = Text(entry, "kind") switch
        {
            "Role" => "Блокировка роли",
            "Server" => "Блокировка на сервере",
            _ => "Наказание",
        };
        var until = Stamp(entry, "expirationTime");
        var state = revoked ? "Снято" : active
            ? until == null ? "Действует бессрочно" : $"Действует до {until}"
            : until == null ? "Срок истёк" : $"Срок истёк {until}";
        if (Stamp(entry, "banTime") is { } began)
            state += $" · начало {began}";
        var roles = Items(entry, "roles").Where(r => r.ValueKind == JsonValueKind.String)
            .Select(r => Tracker(r.GetString())).ToArray();
        if (roles.Length > 0)
            state += "\n" + SafeText(string.Join(", ", roles), 200);

        card.AddField($"{kind} №{Number(entry, "id")}", state + "\n" + SafeText(Text(entry, "reason"), 480));
    }

    private static string RoundSummary(JsonElement row)
    {
        var mode = Text(row, "preset") switch
        {
            "DistressSignal" => "Сигнал бедствия",
            "Insurgency" => "Восстание",
            "ColonyFall" => "Падение колонии",
            "ForceOnForce" => "Противостояние",
            _ => "Режим неизвестен",
        };
        var result = Text(row, "winner") switch
        {
            "Xeno" => "Победа ксеноморфов",
            "Govfor" => "Победа GOVFOR",
            "Opfor" => "Победа OPFOR",
            "Clf" => "Победа ИНСФОР",
            "Colonists" => "Победа колонистов",
            "Threat" => "Победа угрозы",
            "Draw" => "Ничья",
            _ => "Итог не записан",
        };
        result = Text(row, "result") switch
        {
            "XenoMajorHijackWin" => "Полная победа ксеноморфов",
            "XenoMinorHijackLoss" => "Частичная победа ксеноморфов",
            "MarineMajorXenoWipe" => "Полная победа морпехов",
            "MarineMinorHiveCollapse" => "Частичная победа морпехов",
            "DrawAlmayerAutodestruct" => "Ничья · самоуничтожение",
            "FoFMinorVictory" => result.Replace("Победа", "Частичная победа"),
            "FoFMajorVictory" => result.Replace("Победа", "Полная победа"),
            _ => result,
        };
        var duration = Number(row, "roundDurationSeconds");
        var date = Stamp(row, "started");
        return $"{mode} · {result}" + (date == null ? "" : $"\n{date}") +
            (duration > 0 ? $" · {Duration(duration)}" : "");
    }

    private static string Planet(string? planet)
    {
        var name = planet switch
        {
            null or "" => "Карта не записана",
            "CMUPlanetHopesRetreat" => "JE-1758 Ascanius",
            "CMUPlanetLament" => "LV-376 Ulixes",
            "AUPlanetLV759" => "Hybrisa Metropolitan",
            "AUPlanetLV747" => "Solaris Gulch",
            "AUPlanetLV327" => "Port Nereid",
            "CMUPlanetLV624" => "LV-624 Lazarus Landing",
            "AUPlanetShepherdsPride" => "Shepherds' Pride",
            "AUPlanetSorokyne" => "Sorokyne Strata",
            "AuPlanetChances" => "Chances Claim",
            "AuPlanetFiorina" => "Fiorina Prison",
            "AuPlanetKutjevo" => "Kutjevo Biolab",
            "CMUPlanetVaradero" => "New Varadero",
            "CMUPlanetStableGarrisonDistress" => "Stable Garrison",
            _ => CapitalBoundary().Replace(PlanetPrefix().Replace(planet, ""), " "),
        };
        return SafeText(name, 70);
    }

    private static string LogType(string? type) => type switch
    {
        null or "" or "Unknown" => "Событие",
        "Damaged" => "Урон",
        "Healed" => "Лечение",
        "BulletHit" or "HitScanHit" => "Попадание",
        "MeleeHit" => "Удар",
        "Chat" => "Чат",
        "AdminMessage" => "Сообщение администрации",
        "Pickup" => "Подбор предмета",
        "Drop" => "Предмет выброшен",
        "InteractHand" or "InteractUsing" or "InteractActivate" => "Взаимодействие",
        "Explosion" or "ExplosionHit" => "Взрыв",
        "RoundStartJoin" or "LateJoin" => "Вход в раунд",
        _ => SafeText(CapitalBoundary().Replace(type, " "), 64),
    };

    private static void Metrics(EmbedBuilder card, JsonElement data)
    {
        var rounds = Items(data, "rounds").Take(14).ToArray();
        var missing = Items(data, "unavailable").Where(r => r.ValueKind == JsonValueKind.Number)
            .Select(r => r.GetRawText()).Take(14).ToArray();
        if (rounds.Length > 0 || missing.Length > 0)
        {
            var summary = rounds.Select(row => $"**№{Number(row, "round")}** · всего {Number(row, "opened")} · " +
                $"с ответом {Number(row, "answered")} · закрыто {Number(row, "closed")}");
            card.WithDescription(rounds.Length > 0 ? string.Join('\n', summary) : "За этот период нет архива.");
            if (missing.Length > 0)
                card.AddField("Нет архива раундов", SafeText(string.Join(", ", missing), 500));
            if (Number(data, "nextRound") > 0)
                card.WithFooter($"Загружена часть архива · Следующий раунд №{Number(data, "nextRound")}");
            return;
        }

        var totals = Property(data, "totals");
        if (totals.ValueKind != JsonValueKind.Object)
            totals = data;
        if (Property(totals, "opened").ValueKind == JsonValueKind.Number)
        {
            var total = Number(totals, "opened");
            card.WithDescription(total > 0
                ? $"Сейчас открыто **{Number(totals, "open")}** из {total}\n" +
                  $"С ответом **{Number(totals, "answered")}** · Закрыто **{Number(totals, "closed")}**"
                : "В этом раунде обращений ещё не было.");
        }

        foreach (var (key, label) in new[] { ("medianFirstResponseSeconds", "Первый ответ · медиана"),
                     ("meanCloseSeconds", "До закрытия · в среднем") })
        {
            if (Property(totals, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var seconds) &&
                double.IsFinite(seconds) && seconds is >= 0 and <= int.MaxValue)
                card.AddField(label, seconds < 60 ? $"{seconds:0.#} с" : Duration((long) seconds), inline: true);
        }
        if (card.Description == null && card.Fields.Count == 0)
            card.WithDescription("Статистика пока недоступна.");
    }

    private static void FinishPage(EmbedBuilder card, int page, string empty)
    {
        if (card.Fields.Count == 0)
            card.AddField("Нет записей", page == 1 ? empty : "Более ранних записей нет.");
        else
            card.WithFooter($"Сначала новые · Стр. {page}");
    }

    public static string TranscriptExport(JsonElement data)
    {
        var output = new StringBuilder();
        var ticket = Property(data, "ticket");
        // Only a staff ticket includes the player's UUID. Keep private lines out of a personal export.
        var staff = Guid.TryParse(Text(ticket, "player"), out var player) && player != Guid.Empty;
        foreach (var row in Items(data, "history"))
        {
            if (!staff && StaffOnly(row))
                continue;
            output.AppendLine($"{Text(row, "sentAt")} · {MessageLabel(row, ticket)}");
            output.AppendLine(MessageBody(row));
            output.AppendLine();
        }
        return output.ToString();
    }

    public static string LogExport(JsonElement data)
    {
        var output = new StringBuilder();
        foreach (var row in Items(data, "records"))
        {
            var type = Text(row, "typeName") ?? Text(row, "type");
            output.AppendLine($"{Number(row, "id")} · {Text(row, "date")} · {type} · {Text(row, "message")}");
        }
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

    private static bool Flag(JsonElement entry, string name) => Property(entry, name).ValueKind == JsonValueKind.True;

    private static string? Stamp(JsonElement entry, string property, string format = "f")
        => DateTimeOffset.TryParse(Text(entry, property), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? $"<t:{date.ToUnixTimeSeconds()}:{format}>" : null;

    private static string Duration(long seconds)
    {
        var minutes = Math.Max(0, seconds) / 60;
        if (seconds is > 0 and < 60)
            return $"{seconds} с";
        return minutes < 60 ? $"{minutes} мин" : $"{minutes / 60} ч {minutes % 60:00} мин";
    }

    private static string PlainText(string? text) => GameMarkup().Replace(text ?? "", "").Trim();

    [GeneratedRegex(@"(?<!\\)\[/?(?:bold|italic|color|font|url|size|head|mono|bgcolor|cmdlink)(?:[= ][^\]\r\n]*)?\]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GameMarkup();

    [GeneratedRegex(@"^(?:CMU|AU)Planet", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlanetPrefix();

    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z])")]
    private static partial Regex CapitalBoundary();
}
