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
            "tickets" or "tickets/history" or "tickets/archive" => "Дежурство",
            "staff/find" or "staff/profile" => "Служебный профиль",
            "staff/notes" or "staff/penalties" or "staff/roles" => "Модерация",
            "staff/logs" or "staff/ticket-metrics" => "Дежурство",
            "profile/public" => "Публичный профиль",
            "profile/progress" or "profile/roles" => "Доступ к ролям",
            _ => "Личный профиль",
        };
        card.WithAuthor($"RuCM Nexus · {section}");

        switch (route)
        {
            case "tickets":
                Queue(card, data, page);
                break;

            case "tickets/history":
            case "tickets/self":
            case "tickets/archive":
                Conversation(card, data, page, route);
                break;

            case "staff/find":
                var matches = Items(data, "players").Take(5).Select(row =>
                    $"**{SafeText(Text(row, "account"), 68)}**" +
                    (Stamp(row, "lastSeen", "R") is { } seen ? $" · вход {seen}" : "")).ToArray();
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
                if (Property(data, "rounds30").ValueKind == JsonValueKind.Number)
                    card.AddField("За 30 дней", $"Завершённых раундов · **{Number(data, "rounds30")}**");
                var publicRoles = Items(data, "roles").Take(3).Select(row =>
                    $"{SafeText(Text(row, "name"), 76)} · **{Duration(Number(row, "seconds"))}**").ToArray();
                if (publicRoles.Length > 0)
                    card.AddField("Игровое время по ролям", string.Join("\n", publicRoles));
                var publicCharacters = Items(data, "characters").Take(3).Select(row =>
                    $"{SafeText(Text(row, "name"), 70)} · {SafeText(Text(row, "species"), 50)}").ToArray();
                if (publicCharacters.Length > 0)
                    card.AddField("Персонажи", string.Join("\n", publicCharacters));
                card.WithFooter("Только данные, открытые для просмотра игроками.");
                break;

            case "profile/roles":
            case "staff/roles":
                var staff = route == "staff/roles";
                var roles = Items(data, "roles").Take(5).Select(role =>
                    $"**{SafeText(PlainText(Text(role, "name")), 92)}**" +
                    (!staff && Flag(role, "whitelisted") ? Flag(role, "hasAccess") ? " · доступ есть" : " · нужен допуск" : "")).ToArray();
                card.WithDescription(roles.Length == 0 ? "Ролей не найдено. Попробуй другое название."
                    : string.Join("\n\n", roles));
                if (roles.Length > 0)
                    card.WithFooter(staff ? $"Выбери роль для ограничения · Стр. {page}" : $"Выбери роль для проверки · Стр. {page}");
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
            case "staff/notes":
            case "staff/logs":
                Records(card, route, data, page);
                break;

            case "staff/ticket-metrics":
                Metrics(card, data);
                break;

            default:
                throw new JsonException("Unknown Nexus view.");
        }

        return card.Build();
    }

    private static void Queue(EmbedBuilder card, JsonElement data, int page)
    {
        var counts = Property(data, "counts");
        var filter = Text(data, "filter");
        var total = Number(data, "total");
        var round = Number(data, "round");
        card.WithAuthor(round > 0 ? $"RuCM Nexus · Дежурство · Раунд №{round}" : "RuCM Nexus · Дежурство");
        if (counts.ValueKind == JsonValueKind.Object)
        {
            card.WithDescription($"Без ответа **{Number(counts, "waiting")}** · Свободно **{Number(counts, "open")}**\n" +
                $"Активно **{Number(counts, "active")}** · У тебя **{Number(counts, "mine")}** · Закрыто **{Number(counts, "closed")}**");
        }
        else
            card.WithDescription($"Обращений **{total}**");

        foreach (var ticket in Items(data, "tickets").Take(6))
        {
            if (Waiting(ticket))
                card.WithColor(Amber);

            var name = $"№{Number(ticket, "id")} · {SafeText(Text(ticket, "playerName"), 56)}";
            if (Property(ticket, "online").ValueKind == JsonValueKind.False)
                name += " · вне игры";
            var state = TicketState(ticket, personal: false);
            if (Waiting(ticket) && Text(ticket, "latestPlayerPreview") is { Length: > 0 } latest)
                state = $"{SafeText(latest, 105)}\n{state}";
            else if (Text(ticket, "preview") is { Length: > 0 } preview)
            {
                var opening = Waiting(ticket) && Flag(ticket, "answered") ? "Начало · " : "";
                state = $"{opening}{SafeText(preview, 105)}\n{state}";
            }
            card.AddField(name, state);
        }

        if (card.Fields.Count == 0)
        {
            var empty = page > 1 || total > 0 ? "Список изменился. Вернись на предыдущую страницу." : filter switch
            {
                "open" => "Сейчас нет обращений без исполнителя.",
                "mine" => "У тебя нет обращений в работе.",
                "waiting" => "Сейчас никто не ждёт ответа.",
                "closed" => "В этом раунде ещё не закрыли ни одного обращения.",
                _ => "Очередь пуста. Обнови её позже.",
            };
            card.AddField("Обращений нет", empty);
        }
        if (page > 1 || total > card.Fields.Count)
            card.WithFooter($"Стр. {page} · В этой группе {total}");
    }

    private static bool Waiting(JsonElement ticket) =>
        Text(ticket, "status") is "Open" or "Claimed" &&
        (Property(ticket, "waiting").ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => Property(ticket, "answered").ValueKind == JsonValueKind.False,
        });

    private static string TicketState(JsonElement ticket, bool personal)
    {
        var status = Text(ticket, "status");
        var closed = status == "Closed";
        var mine = Flag(ticket, "claimedByMe");
        var state = status switch
        {
            "Closed" => "Закрыто",
            "Claimed" when !personal && mine => "У тебя в работе",
            "Claimed" => "В работе",
            "Open" when !personal => "Свободно",
            "Open" => "В очереди",
            _ => "Статус неизвестен",
        };
        var owner = Text(ticket, closed ? "closedByName" : "claimedByName");
        if (!personal && !string.IsNullOrWhiteSpace(owner) && (closed || !mine))
            state += $" · {SafeText(owner, 50)}";
        if (closed)
            return state + (Stamp(ticket, "closedAt", "R") is { } ended ? $" · {ended}" : "");
        if (personal)
            return state + (Stamp(ticket, "openedAt", "R") is { } opened ? $" · открыто {opened}" : "");

        var answered = Flag(ticket, "answered");
        if (Flag(ticket, "acknowledged") && !answered)
            state += " · Приём подтверждён";
        if (Waiting(ticket))
        {
            var since = Stamp(ticket, "waitingSince", "t");
            if (since == null && !answered && Property(ticket, "waiting").ValueKind == JsonValueKind.Undefined)
                since = Stamp(ticket, "openedAt", "t");
            var label = answered ? "Снова ждёт ответа" : "Ждёт ответа";
            return $"**{label}**" + (since == null ? "" : $" с {since}") + $" · {state}";
        }

        if (answered)
            state += " · Есть ответ";
        if (Stamp(ticket, "lastActivity", "R") is { } last)
            state += $" · сообщение {last}";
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
                    ? Flag(data, "canWrite") ? "Нет открытого обращения. Опиши ситуацию, укажи место и время. Ответ появится здесь до смены раунда."
                        : "В этом раунде у тебя нет обращения."
                    : "У этого игрока нет обращения в текущем раунде.");
                if (personal)
                    ExplainWriting(card, data);
                return;
            }

            var closed = Text(ticket, "status") == "Closed";
            var details = TicketState(ticket, personal);
            if (!personal)
            {
                var player = SafeText(Text(ticket, "playerName"), 64);
                var presence = Property(ticket, "online").ValueKind;
                var label = presence switch
                {
                    JsonValueKind.False => " · Вне игры",
                    JsonValueKind.True => " · В игре",
                    _ => "",
                };
                details = $"**{player}**{label}\n{details}";
                if (!closed && presence == JsonValueKind.False)
                    details += "\nДо смены раунда игрок сможет прочитать ответ в разделе «Мой ахелп».";
            }

            if (round > 0)
                card.WithAuthor($"RuCM Nexus · Раунд №{round}");
            card.WithTitle($"Обращение №{Number(ticket, "id")}").WithDescription(details)
                .WithColor(closed ? Slate : Waiting(ticket) ? Amber : Teal);
            if (personal)
                ExplainWriting(card, data);
            if (Text(ticket, "closeReason") is { Length: > 0 } reason)
                card.AddField("Причина закрытия", SafeText(reason, 800));
        }

        var messages = Items(data, archive ? "entries" : "history")
            .Where(item => !personal || !StaffOnly(item)).Take(archive ? 5 : 4).ToArray();
        foreach (var item in messages)
        {
            var time = Stamp(item, archive ? "timestamp" : "sentAt", "T");
            var body = MessageBody(item, personal);
            var label = MessageLabel(item, ticket, personal);
            card.AddField(SafeText(label, 150), (time == null ? "" : $"{time} · ") + SafeText(body, 290));
        }

        if (messages.Length == 0)
            card.AddField("Переписка", page == 1 ? "Сообщений пока нет." : "Более ранних сообщений нет.");
        else
            card.WithFooter($"Сначала новые · Стр. {page}");
    }

    private static void ExplainWriting(EmbedBuilder card, JsonElement data)
    {
        if (Property(data, "canWrite").ValueKind == JsonValueKind.False)
            card.AddField("Переписка доступна для чтения", Text(data, "writeBlockedReason") == "server-ban"
                ? "При блокировке на сервере используй апелляцию в разделе «Наказания»."
                : "Сейчас отправить сообщение в ахелп нельзя. Обнови карточку позже.");
        else if (Flag(Property(data, "ticket"), "waiting"))
            card.AddField("Сообщение принято", "Администрация ещё не ответила. Обнови переписку, чтобы проверить ответ.");
    }

    private static bool StaffOnly(JsonElement item) => Flag(item, "adminOnly") || Flag(item, "staffOnly");

    // The ticket history is a moving window. Never reuse an ordinal to open a different message.
    private static string MessageKey(JsonElement row) => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(row.GetRawText())));

    internal static IEnumerable<(string, NexusStep)> LongMessages(NexusView view, JsonElement ticket, JsonElement[] rows)
    {
        var personal = view.Route == "tickets/self";
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            if (personal && StaffOnly(row) || SafeText(MessageBody(row, personal), 291).Length <= 290)
                continue;
            var label = MessageLabel(row, ticket, personal);
            var message = view with { Back = view, Selected = new(index + 1, MessageKey(row)) };
            yield return ($"Читать целиком · {index + 1} · {label}", new(message));
        }
    }

    internal static NexusPanel MessageDetail(NexusView view, JsonElement data)
    {
        var personal = view.Route == "tickets/self";
        var archive = view.Route == "tickets/archive";
        var row = Items(data, archive ? "entries" : "history")
            .FirstOrDefault(r => (!personal || !StaffOnly(r)) && MessageKey(r) == view.Selected!.Kind);
        if (row.ValueKind != JsonValueKind.Object)
            throw new NexusNotice("Переписка изменилась. Выбери сообщение заново.", view.Back);

        var ticket = Property(data, "ticket");
        var id = archive ? Number(data, "ticket") : Number(ticket, "id");
        var card = new EmbedBuilder().WithAuthor($"RuCM Nexus · Раунд №{Number(data, "round")} · Ахелп №{id}")
            .WithTitle(SafeText(MessageLabel(row, ticket, personal), 180))
            .WithDescription(SafeText(MessageBody(row, personal), 4050, multiline: true))
            .WithColor(StaffOnly(row) ? Amber : Teal);
        if (Stamp(row, archive ? "timestamp" : "sentAt", "T") is { } time)
            card.AddField("Отправлено", time);
        var panel = new NexusPanel(card.Build());
        panel.Button(0, "К переписке", new(view.Back ?? NexusView.Home), ButtonStyle.Primary);
        return panel;
    }

    private static string MessageLabel(JsonElement item, JsonElement ticket, bool personal)
    {
        var kind = Text(item, "kind");
        if (personal)
            return Flag(item, "acknowledged") ? "Приём подтверждён" : Flag(item, "fromMe") ? "Ты" : "Администрация";
        if (Text(item, "status") != null)
            return "Статус обращения";

        var name = Text(item, "authorName");
        var author = string.IsNullOrWhiteSpace(name) ? "" : " · " + name;
        if (kind == null && Guid.TryParse(Text(item, "author"), out var id))
            kind = id == Guid.Empty ? "system" :
                Guid.TryParse(Text(ticket, "player") ?? Text(item, "player"), out var player) && player == id
                    ? "player" : "staff";
        var label = kind switch
        {
            "system" => StaffOnly(item) ? "Служебное событие" : "Событие",
            _ when StaffOnly(item) => "Только для админов" + author,
            "acknowledge" => "Приём подтверждён" + author,
            "player" => "Игрок" + author,
            "staff" => "Ответ игроку" + author,
            _ => "Сообщение" + author,
        };
        if (Date(item, "sentAt") < Date(ticket, "openedAt"))
            label = "Ранее в раунде · " + label;
        return label;
    }

    private static string MessageBody(JsonElement item, bool personal)
    {
        var body = Text(item, "text") ?? "";
        if (personal)
            return body;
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

        // Staff history provides unformatted text. Old and archived lines include game tags and command links.
        return Text(item, "body") ?? PlainText(body).Replace(@"\[", "[").Replace(@"\]", "]").Trim();
    }

    private static void StaffProfile(EmbedBuilder card, JsonElement data, int page)
    {
        var online = Flag(data, "online");
        var status = online ? "**В игре**" : "**Вне игры**";
        if (Stamp(data, "lastSeen", "R") is { } last)
            status += $" · последний вход {last}";
        card.WithTitle(SafeText(Text(data, "account"), 80)).WithDescription(status)
            .WithColor(online ? Teal : Slate);
        if (online)
        {
            var current = new[] { Text(data, "currentCharacter"), Text(data, "currentRole") }
                .Where(value => !string.IsNullOrWhiteSpace(value) && !Guid.TryParse(value, out _))
                .Select(value => SafeText(PlainText(value), 80)).ToArray();
            if (current.Length > 0)
                card.AddField("Сейчас в раунде", string.Join(" · ", current));
        }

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
            var heading = page == 1 ? "Последний завершённый раунд" : "Раунд";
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
            card.WithDescription($"Требования по времени · **{requirements.Length - pending.Length} из {requirements.Length}**")
                .WithColor(Amber);
            var missing = pending.Take(5).Select(row =>
            {
                var name = PlainText(Text(row, "name"));
                var text = PlainText(Text(row, "text"));
                var target = Number(row, "requiredSeconds");
                if (target > 0 && !Flag(row, "inverted") && Property(row, "currentSeconds").ValueKind == JsonValueKind.Number)
                {
                    var actual = Math.Max(0, Number(row, "currentSeconds"));
                    var label = name.Length == 0 ? "Игровое время" : SafeText(name, 66);
                    return $"{label} · {Duration(actual)} из {Duration(target)}\n" +
                        NexusPortal.Bar((int)Math.Clamp(actual * 100d / target, 0, 99));
                }
                if (text.Length == 0)
                    return "• " + Requirement(row);
                if (name.Length > 0 && !text.Contains(name, StringComparison.OrdinalIgnoreCase))
                    text = $"{name} · {text}";
                return "• " + SafeText(text, 175);
            });
            var more = pending.Length > 5 ? $"\nЕщё требований · {pending.Length - 5}" : "";
            card.AddField("Что осталось", string.Join('\n', missing) + more);
        }

        var done = requirements.Where(row => Flag(row, "met") && Number(row, "requiredSeconds") > 0)
            .Take(5).Select(row => "✓ " + Requirement(row)).ToArray();
        if (done.Length > 0)
            card.AddField("Выполнено", string.Join('\n', done));

        if (Property(data, "timersEnabled").ValueKind == JsonValueKind.False)
            card.AddField("Настройки сервера", "Сейчас ограничения по игровому времени отключены.");
        if (Flag(data, "whitelisted"))
            card.AddField("Отдельный допуск", Property(data, "whitelistEnabled").ValueKind == JsonValueKind.False
                ? "Сейчас проверка допуска отключена." : Flag(data, "hasAccess") ? "✓ Допуск уже есть."
                  : Flag(data, "canApply") ? "Можно подать заявку прямо здесь."
                  : "Для выбора роли нужно разрешение администрации.");
        if (Flag(data, "govforTraining"))
            card.AddField("Подготовка GOVFOR", "Во «Восстании» нужны зачёты и допуск инструктора. Проверь «Личное дело» в лобби.");
    }

    private static string Requirement(JsonElement row)
    {
        if (Number(row, "requiredSeconds") <= 0)
            return "Требование по времени пока не выполнено.";

        var scope = PlainText(Text(row, "name"));
        var name = scope.Length > 0 ? SafeText(scope, 74) : "Игровое время";
        var threshold = Flag(row, "inverted") ? "меньше" : "не менее";
        return $"{name} · {threshold} {Duration(Number(row, "requiredSeconds"))}";
    }

    private static void Records(EmbedBuilder card, string route, JsonElement data, int page)
    {
        if (route == "staff/logs")
        {
            if (Number(data, "round") > 0)
                card.WithDescription($"Раунд **№{Number(data, "round")}**");
            foreach (var row in Items(data, "records").Take(5))
            {
                var important = Impact(row) is "High" or "Extreme";
                if (important)
                    card.WithColor(Amber);
                var level = important ? $" · {Importance(row)} важность" : "";
                var time = Stamp(row, "date", "T");
                card.AddField($"{RecordTitle(route, row)}{level}", (time == null ? "" : $"{time} · ") +
                    SafeText(Text(row, "message"), 190));
            }
            if (card.Fields.Count == 0)
                card.AddField("Нет событий", "Проверь раунд и условия поиска.");
            return;
        }

        if (route != "penalties/self" && Text(data, "account") is { } account)
            card.WithDescription($"**{SafeText(account, 80)}** · Всего записей **{Number(data, "total")}**");
        var notes = route == "staff/notes";
        foreach (var row in Items(data, notes ? "notes" : "penalties").Take(5))
        {
            var title = RecordTitle(route, row);
            if (notes)
            {
                if (Text(row, "severity") == "High" && !Flag(row, "deleted"))
                    card.WithColor(Amber);
                card.AddField(title + NoteFlags(row), SafeText(Text(row, "message"), 180) + "\n" +
                    NoteAuthor(row) + Rounds(row, "rounds"));
            }
            else
            {
                if (Active(row))
                    card.WithColor(Amber);
                var roles = AffectedRoles(row, 110);
                card.AddField(title, PenaltyState(row) + (roles.Length > 0 ? $"\n{roles}" : "") + "\n" +
                    SafeText(Text(row, "reason"), 175));
            }
        }
        FinishPage(card, page, notes ? "У игрока ещё нет служебных записей." : "В истории нет наказаний.");
    }

    // The full body goes in Description. A 2,000-character entry fits even if every character needs escaping.
    internal static Embed Detail(string route, JsonElement data, JsonElement row)
    {
        if (row.ValueKind != JsonValueKind.Object)
            throw new JsonException("Missing Nexus record.");
        var card = new EmbedBuilder().WithColor(Teal).WithTitle(RecordTitle(route, row));
        var author = route switch
        {
            "staff/logs" => $"Журнал · Раунд №{Number(data, "round")}",
            "penalties/self" => "Мои наказания",
            _ => SafeText(Text(data, "account"), 72),
        };
        card.WithAuthor($"RuCM Nexus · {author}");
        var body = Text(row, route is "staff/notes" or "staff/logs" ? "message" : "reason");
        card.WithDescription(SafeText(body, 4060, multiline: true));

        switch (route)
        {
            case "staff/logs":
                if (Impact(row) is "High" or "Extreme")
                    card.WithColor(Amber);
                if (Stamp(row, "date", "d") is { } date)
                    card.AddField("Время", $"{date} · {Stamp(row, "date", "T")}", inline: true);
                if (Importance(row) is { } importance)
                    card.AddField("Важность", importance, inline: true);
                break;
            case "staff/notes":
                var flags = NoteFlags(row);
                if (flags.Length > 0)
                    card.WithTitle(card.Title + flags);
                if (Flag(row, "deleted"))
                    card.WithColor(Slate);
                else if (Text(row, "severity") == "High")
                    card.WithColor(Amber);
                card.AddField("Автор", NoteAuthor(row) + Rounds(row, "rounds"));
                if (Date(row, "lastEditedAt") > Date(row, "createdAt"))
                    card.AddField("Последняя правка", $"{SafeText(Text(row, "editor"), 60)} · {Stamp(row, "lastEditedAt")}");
                if (Stamp(row, "expirationTime") is { } expires)
                    card.AddField("Окончание срока", expires);
                break;
            case "staff/penalties":
            case "penalties/self":
                card.WithColor(Active(row) ? Amber : Slate);
                card.AddField("Состояние", PenaltyState(row));
                if (AffectedRoles(row, 940) is { Length: > 0 } roles)
                    card.AddField("Затронутые роли", roles);
                if (Stamp(row, "banTime") is { } issued)
                    card.AddField("Дата выдачи", issued + Rounds(row, "roundIds"));
                break;
        }
        return card.Build();
    }

    private static string RecordTitle(string route, JsonElement row)
    {
        var type = route switch
        {
            "staff/logs" => LogType(Text(row, "typeName") ?? Text(row, "type")),
            "staff/notes" => Text(row, "kind") switch
            {
                "Watchlist" => "Наблюдение",
                "Message" => "Сообщение",
                "Ban" => "Блокировка",
                "Note" => "Заметка",
                _ => "Запись",
            },
            "penalties/self" or "staff/penalties" => Text(row, "kind") switch
            {
                "Role" => "Ограничение роли",
                "Server" => "Блокировка на сервере",
                _ => "Наказание",
            },
            _ => throw new JsonException("Unsupported Nexus record."),
        };
        return $"{type} №{Number(row, "id")}";
    }

    private static string NoteFlags(JsonElement row)
    {
        var flags = Text(row, "severity") switch
        {
            "High" => " · Высокая важность",
            "Medium" => " · Средняя важность",
            "Minor" => " · Низкая важность",
            _ => "",
        };
        if (Flag(row, "secret"))
            flags += " · Только для админов";
        if (Flag(row, "deleted"))
            flags += " · В архиве";
        return flags;
    }

    private static string NoteAuthor(JsonElement row)
    {
        var name = SafeText(Text(row, "author"), 56);
        return Stamp(row, "createdAt") is { } created ? $"{name} · {created}" : name;
    }

    private static string Rounds(JsonElement row, string name)
    {
        var ids = Items(row, name).Where(id => id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var n) && n > 0)
            .Take(5).Select(id => $"№{id.GetInt32()}").ToArray();
        return ids.Length == 0 ? "" : " · " + string.Join(", ", ids.Take(4)) + (ids.Length > 4 ? "…" : "");
    }

    private static string? Impact(JsonElement row)
    {
        var value = Property(row, "impact");
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n)
            ? n switch { -1 => "Low", 0 => "Medium", 1 => "High", 2 => "Extreme", _ => null }
            : Text(row, "impact");
    }

    private static string? Importance(JsonElement row) => Impact(row) switch
    {
        "Extreme" => "Критическая",
        "High" => "Высокая",
        "Medium" => "Средняя",
        "Low" => "Низкая",
        _ => null,
    };

    private static bool Active(JsonElement row) => !Flag(row, "revoked") && Flag(row, "active");

    private static string PenaltyState(JsonElement row)
    {
        if (Flag(row, "revoked"))
            return "Снято";
        var until = Stamp(row, "expirationTime");
        if (Active(row))
            return until == null ? "Действует бессрочно" : $"Действует до {until}";
        return until == null ? "Срок истёк" : $"Срок истёк {until}";
    }

    internal static string PenaltyScope(JsonElement row)
    {
        var type = Text(row, "kind") == "Role" ? "Ограничение роли" : "Блокировка на сервере";
        var roles = AffectedRoles(row, 200);
        return $"{type}{(roles.Length == 0 ? "" : " · " + roles)}\n{PenaltyState(row)}";
    }

    private static string AffectedRoles(JsonElement row, int limit)
    {
        var roles = Items(row, "roles").Where(r => r.ValueKind == JsonValueKind.String)
            .Select(r => Tracker(r.GetString())).ToArray();
        return roles.Length > 0 ? SafeText(string.Join(", ", roles), limit) : "";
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

    internal static string Planet(string? planet)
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

    private static void Metrics(EmbedBuilder card, JsonElement data)
    {
        var rounds = Items(data, "rounds").Take(14).ToArray();
        var missing = Items(data, "unavailable").Where(r => r.ValueKind == JsonValueKind.Number)
            .Select(r => r.GetRawText()).Take(14).ToArray();
        if (rounds.Length > 0 || missing.Length > 0)
        {
            var summary = rounds.Select(row => $"**№{Number(row, "round")}** · всего {Number(row, "opened")} · " +
                $"с ответом {Number(row, "answered")} · закрыто {Number(row, "closed")}");
            card.WithTitle("Дежурство по раундам").WithDescription(rounds.Length > 0
                ? string.Join('\n', summary) : "За этот период нет архива.");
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
            if (Number(data, "round") > 0)
                card.WithTitle($"Дежурство · Раунд №{Number(data, "round")}");
            var waiting = Property(totals, "waiting").ValueKind == JsonValueKind.Number
                ? $" · Ждут ответа **{Number(totals, "waiting")}**" : "";
            card.WithDescription(total > 0
                ? $"Активно **{Number(totals, "open")}** из {total}{waiting}\n" +
                  $"С ответом **{Number(totals, "answered")}** · Закрыто **{Number(totals, "closed")}**"
                : "В этом раунде обращений ещё не было.");
            if (Number(totals, "waiting") > 0)
                card.WithColor(Amber);
        }

        foreach (var (key, label) in new[] { ("medianFirstResponseSeconds", "Первый ответ · медиана"),
                     ("meanCloseSeconds", "До закрытия · в среднем") })
        {
            if (Property(totals, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetDouble(out var seconds) &&
                double.IsFinite(seconds) && seconds is >= 0 and <= int.MaxValue)
                card.AddField(label, seconds < 60 ? $"{seconds:0.#} с" :
                    seconds < 3600 ? $"{(int) seconds / 60} мин {(int) seconds % 60:00} с" : Duration((long) seconds), inline: true);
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

    public static string TranscriptExport(JsonElement data, bool staff = false)
    {
        var output = new StringBuilder();
        var ticket = Property(data, "ticket");
        // Only an explicitly authorized staff export may include internal discussion.
        staff = staff && Guid.TryParse(Text(ticket, "player"), out var player) && player != Guid.Empty;
        foreach (var row in Items(data, "history"))
        {
            if (!staff && StaffOnly(row))
                continue;
            if (output.Length == 0)
            {
                var name = staff ? $" · {Text(ticket, "playerName")}" : "";
                output.AppendLine($"Раунд №{Number(data, "round")} · Обращение №{Number(ticket, "id")}{name}");
                output.AppendLine("Переписка за раунд · Сначала новые · Время UTC").AppendLine();
            }
            output.AppendLine($"{UtcDate(row, "sentAt")} · {MessageLabel(row, ticket, !staff)}");
            output.AppendLine(MessageBody(row, !staff)).AppendLine();
        }
        return output.ToString();
    }

    public static string LogExport(JsonElement data)
    {
        var output = new StringBuilder();
        foreach (var row in Items(data, "records"))
        {
            if (output.Length == 0)
                output.AppendLine($"Игровой журнал · Раунд №{Number(data, "round")} · Время UTC").AppendLine();
            var type = Text(row, "typeName") ?? Text(row, "type") ?? "Событие";
            var impact = Importance(row) is { } level ? $" · {level} важность" : "";
            output.AppendLine($"{UtcDate(row, "date")} · №{Number(row, "id")} · {type}{impact}");
            output.AppendLine(Text(row, "message")).AppendLine();
        }
        return output.ToString();
    }

    private static string UtcDate(JsonElement row, string name) =>
        Date(row, name)?.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) ?? "—";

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

    private static DateTimeOffset? Date(JsonElement entry, string property) =>
        DateTimeOffset.TryParse(Text(entry, property), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date : null;

    private static string? Stamp(JsonElement entry, string property, string format = "f") =>
        Date(entry, property) is { } date ? $"<t:{date.ToUnixTimeSeconds()}:{format}>" : null;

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
