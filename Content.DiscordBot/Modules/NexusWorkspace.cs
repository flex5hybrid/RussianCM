using System.Globalization;
using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusCards;

namespace Content.DiscordBot.Modules;

internal static class NexusWorkspace
{
    internal static NexusPanel Render(NexusView view, JsonElement data, NexusAccess rights, string avatar)
    {
        if (data.ValueKind != JsonValueKind.Object)
            throw new JsonException();

        if (view.Route == "profile/self")
            return Personal(view, data, rights, avatar);

        if (view.Route is "tickets" or "tickets/history" or "tickets/self")
            view = BindTicket(view, data);

        if (view.Route is "staff/profile" or "staff/notes" or "staff/penalties" &&
            Guid.TryParse(Text(data, "player"), out var player))
            view = view with { Player = player, Account = Text(data, "account"), Query = $"player={player:D}" };

        var window = Window.Create(view, data);
        view = window.View;
        var panel = new NexusPanel(Build(view.Route, view.Title, window.Payload, window.Number));
        switch (view.Route)
        {
            case "tickets":
                Queue(panel, view, window.Rows, rights);
                break;
            case "tickets/history":
                Ticket(panel, view, Property(data, "ticket"), rights, window.Rows.Length != 0);
                break;
            case "profile/roles":
                panel.Menu(0, "Проверить требования роли", window.Rows.Where(r => !string.IsNullOrEmpty(Text(r, "id")))
                    .Select(r => (Text(r, "name") ?? "Роль", new NexusStep(new NexusView("profile/progress",
                        "Допуск по времени", "role=" + Uri.EscapeDataString(Text(r, "id")!), Back: view)))));
                break;
            case "staff/find":
                var matches = new List<(string, NexusStep)>();
                foreach (var row in window.Rows)
                {
                    if (Guid.TryParse(Text(row, "player") ?? Text(row, "id"), out var target))
                        matches.Add((Text(row, "account") ?? "Игрок", new NexusStep(StaffProfile(target, view))));
                }
                panel.Menu(0, "Открыть профиль игрока", matches);
                panel.Button(1, "Новый поиск", new(view, "find"), ButtonStyle.Primary);
                break;
            case "staff/profile":
            case "staff/notes":
            case "staff/penalties":
                Staff(panel, view, rights, window.Rows);
                break;
            case "penalties/self":
                if (Uri.TryCreate(Text(data, "appeal"), UriKind.Absolute, out var link) &&
                    link.Scheme == "https" && link.UserInfo.Length == 0 && link.AbsoluteUri.Length <= 512)
                    panel.Link(0, "Подать апелляцию", link);
                break;
            case "staff/logs":
                panel.Button(0, "Искать в журнале", new(view, "log-search"), ButtonStyle.Primary);
                if (view.Query.Contains("text=", StringComparison.Ordinal))
                {
                    panel.Button(0, "Сбросить поиск", new(view with
                    {
                        Title = view.Player == null ? "Игровой журнал" : "События игрока",
                        Query = LogScope(view), Cursors = null,
                    }));
                }
                break;
        }

        if (window.Previous != null)
            panel.Button(3, Chronological(view) ? "← Новее" : "← Назад", new(window.Previous));
        if (window.Next != null)
            panel.Button(3, Chronological(view) ? "Старее →" : "Далее →", new(window.Next));

        if (view.Route is "tickets/self" or "staff/logs" && window.Rows.Length != 0)
            panel.Button(3, "Скачать TXT", new(view, "export"));

        if (view.Back != null)
            panel.Button(4, BackLabel(view.Back), new(view.Back));
        else if (view.Route == "tickets/history")
            panel.Button(4, "К очереди", new(NexusView.Queue()));
        else if (view.Route != "tickets")
            panel.Button(4, "В начало", new(NexusView.Home));

        if (view.Route != "profile/roles")
            panel.Button(4, "Обновить", new(view));
        if (view.Route == "tickets")
            panel.Button(4, "Мой профиль", new(NexusView.Profile));
        return panel;
    }

    private static bool Chronological(NexusView view) =>
        view.Route is "tickets/history" or "tickets/self" or "staff/logs" or "rounds/self" or "staff/notes";

    internal static string LogScope(NexusView view) =>
        string.Join("&", view.Query.Split('&').Where(item => item.StartsWith("player=", StringComparison.Ordinal))
            .Prepend($"round={view.Round}"));

    private static string BackLabel(NexusView back) => back.Route switch
    {
        "tickets" => "К очереди",
        "tickets/history" => $"К обращению №{back.Ticket}",
        "staff/find" => "К результатам",
        "profile/self" or "staff/profile" => "К профилю",
        "profile/roles" => "К ролям",
        _ => "Вернуться",
    };

    private static NexusPanel Personal(NexusView view, JsonElement data, NexusAccess rights, string avatar)
    {
        var panel = new NexusPanel(NexusProfileCard.Build(data, view.Page, avatar, view.Details));
        if (view.Details)
        {
            if (view.Page > 0)
                panel.Button(0, "← Назад", new(view with { Page = view.Page - 1 }));
            if (Int(data, "totalTrackers") > (view.Page + 1) * 25 && view.Page < 199)
                panel.Button(0, "Далее →", new(view with { Page = view.Page + 1 }));
            panel.Button(0, "Кратко", new(NexusView.Profile));
        }
        else if (Int(data, "totalTrackers") > 3 ||
            Property(data, "characters") is { ValueKind: JsonValueKind.Array } people && people.GetArrayLength() > 2)
            panel.Button(0, "Подробнее", new(view with { Details = true }));

        panel.Button(0, "Допуск к ролям", new(new("profile/roles", "Роли с требованиями по времени", Back: view)), ButtonStyle.Primary);
        panel.Button(1, "Мои раунды", new(new("rounds/self", "История раундов", Back: view)));
        panel.Button(1, "Мой ахелп", new(new("tickets/self", "Моё обращение", Back: view)));
        panel.Button(1, "Наказания", new(new("penalties/self", "Мои наказания", Back: view)));
        if (rights.Tickets)
            panel.Button(2, "Дежурство", new(NexusView.Queue()), ButtonStyle.Success);
        StaffTools(panel, view, rights, 2);
        return panel;
    }

    private static void StaffTools(NexusPanel panel, NexusView view, NexusAccess rights, int row)
    {
        if (rights.Profiles)
            panel.Button(row, "Найти игрока", new(view, "find"));
        if (rights.Logs)
            panel.Button(row, "Журнал", new(new("staff/logs", "Игровой журнал", Back: view)));
        if (rights.Metrics)
            panel.Button(row, "Сводка", new(new("staff/ticket-metrics", "Дежурство за раунд", Back: view)));
    }

    private static NexusView BindTicket(NexusView view, JsonElement data)
    {
        var round = Int(data, "round");
        Guid.TryParse(Text(data, "instance"), out var instance);
        if (view.Round != 0 && view.Round != round || view.Instance != null && instance != view.Instance)
            throw new NexusNotice("Раунд сменился. Открой актуальную очередь.", NexusView.Home);

        if (view.Route == "tickets/self" && instance == Guid.Empty)
            return view;
        if (instance == Guid.Empty)
            throw new JsonException();

        view = view with { Instance = instance, Round = round };
        if (view.Route != "tickets/history")
            return view;

        var ticket = Property(data, "ticket");
        if (ticket.ValueKind == JsonValueKind.Null && view.Ticket == 0)
            return view;
        var id = Int(ticket, "id");
        if (!Guid.TryParse(Text(ticket, "player"), out var player) || player == Guid.Empty || id <= 0 ||
            view.Ticket > 0 && view.Ticket != id || view.Player != null && view.Player != player)
            throw new NexusNotice("Обращение изменилось. Проверь очередь.", NexusView.Queue());

        return view with { Ticket = id, Player = player, Account = Text(ticket, "playerName"),
            Query = $"ticket={id}&player={player:D}" };
    }

    private static void Queue(NexusPanel panel, NexusView view, JsonElement[] rows, NexusAccess rights)
    {
        foreach (var (filter, title) in new[] { ("active", "Активные"), ("open", "Свободные"),
                     ("mine", "Мои"), ("closed", "Закрытые") })
        {
            var next = NexusView.Queue(filter);
            panel.Button(0, title, new(next), next.Query == view.Query ? ButtonStyle.Primary : ButtonStyle.Secondary);
        }

        var tickets = new List<(string, NexusStep)>();
        foreach (var item in rows)
        {
            var id = Int(item, "id");
            if (id <= 0 || !Guid.TryParse(Text(item, "player"), out var target))
                continue;
            var detail = new NexusView("tickets/history", "Обращение", $"ticket={id}&player={target:D}",
                Back: view, Instance: view.Instance, Round: view.Round, Player: target, Ticket: id);
            tickets.Add(($"№{id} · {Text(item, "playerName")}", new(detail)));
        }
        panel.Menu(1, "Открыть обращение", tickets);
        StaffTools(panel, view, rights, 2);
    }

    private static void Ticket(NexusPanel panel, NexusView view, JsonElement ticket, NexusAccess rights, bool hasHistory)
    {
        if (view.Player is not { } target || view.Ticket <= 0 || !rights.Tickets)
            return;

        var state = Text(ticket, "status");
        var mine = Property(ticket, "claimedByMe").ValueKind == JsonValueKind.True;
        var tools = new List<(string, NexusStep)>();
        if (state == "Closed")
            panel.Button(0, "Открыть заново", new(view, "reopen"), ButtonStyle.Primary);
        else if (state is "Open" or "Claimed")
        {
            if (state == "Open")
                panel.Button(0, "Взять", new(view, "claim"), ButtonStyle.Success);
            panel.Button(0, "Ответить игроку", new(view, "reply"), ButtonStyle.Primary);
            panel.Button(0, "Для админов", new(view, "comment"));
            if (mine)
            {
                panel.Button(0, "Закрыть", new(view, "close"), ButtonStyle.Danger);
                tools.Add(("Передать", new(view, "assign")));
                tools.Add(("Освободить", new(view, "release")));
            }
            else if (rights.Metrics)
                tools.Add(("Назначить", new(view, "assign")));
        }

        if (rights.Profiles)
            panel.Button(1, "Профиль игрока", new(StaffProfile(target, view)));
        if (rights.Logs)
            panel.Button(1, "События игрока", new(PlayerLogs(view, target)));
        if (hasHistory)
            tools.Add(("Скачать TXT", new(view, "export")));
        if (tools.Count == 1)
            panel.Button(2, tools[0].Item1, tools[0].Item2);
        else
            panel.Menu(2, mine ? "Передача и другие действия" : "Другие действия", tools);
    }

    private static NexusView StaffProfile(Guid player, NexusView back) =>
        new("staff/profile", "Профиль игрока", $"player={player:D}", Back: back, Player: player, Round: back.Round);

    private static NexusView PlayerLogs(NexusView view, Guid player) =>
        new("staff/logs", $"События · {NexusPanel.Limit(view.Account, 55)}",
            $"player={player:D}&round={view.Round}", Back: view, Player: player, Round: view.Round);

    private static void Staff(NexusPanel panel, NexusView view, NexusAccess rights, JsonElement[] rows)
    {
        if (view.Player is not { } player)
            return;

        if (view.Route == "staff/profile")
        {
            if (rights.Profiles)
                panel.Button(0, "Заметки", new(new("staff/notes", "Заметки", view.Query, Back: view, Player: player)));
            if (rights.Penalties)
                panel.Button(0, "Наказания", new(new("staff/penalties", "Наказания", view.Query, Back: view, Player: player)));
            if (rights.Logs)
                panel.Button(0, "События игрока", new(PlayerLogs(view, player)));
        }

        if (view.Route == "staff/notes" && rights.NotesWrite)
        {
            var choices = new List<(string, NexusStep)>();
            foreach (var note in rows)
            {
                if (Text(note, "kind") != "Note" || Property(note, "deleted").ValueKind == JsonValueKind.True || Int(note, "id") <= 0 ||
                    !DateTimeOffset.TryParse(Text(note, "lastEditedAt") ?? Text(note, "createdAt"),
                        CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var revision))
                    continue;

                var id = Int(note, "id");
                choices.Add(($"Изменить №{id}", new(view, "edit-note", NoteId: id, Revision: revision)));
                choices.Add(($"В архив · №{id}", new(view, "archive-note", NoteId: id, Revision: revision)));
            }
            panel.Menu(0, "Действия с заметкой", choices);
        }

        if (view.Route is "staff/profile" or "staff/notes" && rights.NotesWrite)
            panel.Button(1, "Добавить заметку", new(view, "add-note"), ButtonStyle.Primary);
    }

    internal static int Int(JsonElement item, string key) =>
        Property(item, key) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var n) ? n : 0;

    // The API and Discord use different page sizes. Preserve the API boundary, including the final short slice.
    private sealed record Window(NexusView View, JsonElement Payload, JsonElement[] Rows, int Number,
        NexusView? Previous, NexusView? Next)
    {
        internal static Window Create(NexusView view, JsonElement data)
        {
            var key = view.Route switch
            {
                "tickets" => "tickets",
                "tickets/history" or "tickets/self" => "history",
                "tickets/archive" => "entries",
                "staff/find" => "players",
                "staff/logs" => "records",
                "staff/notes" => "notes",
                "staff/penalties" or "penalties/self" => "penalties",
                "rounds/self" => "rounds",
                "profile/roles" => "roles",
                _ => null,
            };
            if (key == null)
                return new(view, data, [], view.Page + 1, null, null);

            var all = Property(data, key);
            if (all.ValueKind != JsonValueKind.Array)
                throw new JsonException();

            var count = all.GetArrayLength();
            var size = key == "history" ? 4 : 5;
            var slices = (25 + size - 1) / size;
            var slice = Math.Min(view.Slice, Math.Max(0, count - 1) / size);
            view = view with { Slice = slice };
            var rows = all.EnumerateArray().Skip(slice * size).Take(size).ToArray();
            var payload = JsonSerializer.SerializeToElement(data.EnumerateObject().ToDictionary(p => p.Name,
                p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase) ? JsonSerializer.SerializeToElement(rows) : p.Value));
            var number = view.Page * slices + slice + 1;
            var previous = slice > 0 ? view with { Slice = slice - 1 } :
                view.Page > 0 ? view with { Page = view.Page - 1, Slice = slices - 1 } : null;
            var more = Property(data, "total").ValueKind == JsonValueKind.Number
                ? (view.Page + 1) * 25 < Int(data, "total") : count == 25;
            var next = (slice + 1) * size < count ? view with { Slice = slice + 1 } :
                more && view.Page < 199 ? view with { Page = view.Page + 1, Slice = 0 } : null;
            if (key == "records")
            {
                // Seek from the last displayed id, not the last id of a 100-row response.
                var round = Int(data, "round");
                var cursor = rows.Length == 0 ? 0 : Int(rows[^1], "id");
                var search = view.Query.Split('&').Where(s => s.StartsWith("text=", StringComparison.Ordinal) || s.StartsWith("player=", StringComparison.Ordinal));
                var query = string.Join("&", search.Prepend($"round={round}&before={cursor}"));
                var trail = view.Cursors ?? [];
                var current = string.Join("&", view.Query.Split('&').Where(s => s.Length > 0 &&
                    !s.StartsWith("round=", StringComparison.Ordinal)).Prepend($"round={round}"));
                view = view with { Round = round, Query = current };
                next = count > size && cursor > 0 && round > 0
                    ? view with { Query = query, Slice = 0, Cursors = [..trail.TakeLast(49), current] } : null;
                previous = trail.Length == 0 ? null : view with { Query = trail[^1], Cursors = trail[..^1] };
            }

            return new(view, payload, rows, number, previous, next);
        }
    }
}

internal sealed class NexusNotice(string message, NexusView? recovery = null) : Exception(message)
{
    internal NexusView? Recovery { get; } = recovery;
}
