using System.Globalization;
using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusCards;

namespace Content.DiscordBot.Modules;

internal static class NexusWorkspace
{
    internal static NexusPanel Render(NexusView view, JsonElement data, NexusAccess rights, string avatar,
        NexusPreferences? preferences = null)
    {
        if (data.ValueKind != JsonValueKind.Object)
            throw new JsonException();

        if (view.Route == "profile/self")
            return Personal(view, data, rights, avatar, preferences);

        if (view.Route is "tickets" or "tickets/history" or "tickets/self")
            view = BindTicket(view, data);

        if (view.Route is "staff/profile" or "staff/notes" or "staff/penalties" &&
            Guid.TryParse(Text(data, "player"), out var player))
        {
            if (view.Player != null && view.Player != player)
                throw new NexusNotice("Аккаунт изменился. Найди игрока ещё раз.", NexusView.Home);
            view = view with { Player = player, Account = Text(data, "account"), Query = $"player={player:D}" };
        }

        if (view.Selected != null && view.Route is "tickets/history" or "tickets/self" or "tickets/archive")
            return MessageDetail(view, data);
        if (view.Selected != null)
            return NexusRecords.Detail(view, data, rights);
        if (view.Route == "staff/profile" && (view.Details || view.Characters || view.RoundHistory))
            return NexusStaffProfile.Detail(view, data, rights);

        var window = Window.Create(view, data);
        view = window.View;
        var title = view.Route == "staff/logs" ? NexusLogs.Title(view) : view.Title;
        var panel = new NexusPanel(Build(view.Route, title, window.Payload, window.Number));
        switch (view.Route)
        {
            case "tickets":
                Queue(panel, view, window.Rows, rights, preferences);
                break;
            case "tickets/history":
                Ticket(panel, view, Property(data, "ticket"), rights, window.Rows);
                break;
            case "tickets/self":
            case "tickets/archive":
                panel.Menu(0, "Прочитать длинное сообщение", LongMessages(view, Property(data, "ticket"), window.Rows));
                break;
            case "profile/roles":
            case "staff/roles":
                Roles(panel, view, window.Rows);
                break;
            case "profile/progress":
                if (preferences is { Available: true } && view.Query.StartsWith("role=", StringComparison.Ordinal))
                {
                    var role = Uri.UnescapeDataString(view.Query[5..]);
                    var tracking = preferences.Role == role;
                    var pending = Property(data, "requirements") is { ValueKind: JsonValueKind.Array } requirements &&
                        requirements.EnumerateArray().Any(row => Property(row, "met").ValueKind == JsonValueKind.False);
                    if (tracking || pending)
                        panel.Button(0, tracking ? "Убрать напоминание" : preferences.Role == null ? "Напомнить" : "Заменить напоминание",
                            new(view, tracking ? "untrack" : "track", Role: role), ButtonStyle.Primary);
                }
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
                Staff(panel, view, rights, data);
                break;
            case "staff/notes":
            case "staff/penalties":
            case "penalties/self":
                NexusRecords.List(panel, view, data, rights, window.Rows);
                if (view.Route == "penalties/self")
                    NexusRecords.Appeal(panel, data, 1);
                break;
            case "staff/logs":
                NexusLogs.Controls(panel, view, window.Rows);
                break;
            case "staff/ticket-metrics":
                panel.Button(0, "Период", new(view, "metrics-range"));
                if (view.Query.Length > 0)
                    panel.Button(0, "Текущий раунд", new(view with { Query = "" }));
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

    private static string BackLabel(NexusView back) => back.Route switch
    {
        "tickets" => "К очереди",
        "tickets/history" => $"К обращению №{back.Ticket}",
        "staff/find" => "К результатам",
        "profile/self" or "staff/profile" => "К профилю",
        "profile/roles" => "К ролям",
        _ => "Вернуться",
    };

    private static NexusPanel Personal(NexusView view, JsonElement data, NexusAccess rights, string avatar, NexusPreferences? preferences)
    {
        var screen = NexusProfileCard.Create(view, data, avatar);
        var panel = new NexusPanel(screen.Card);
        var profile = view with { Details = false, Characters = false, Page = 0, Slice = 0 };
        if (screen.Previous != null)
            panel.Button(0, "← Назад", new(screen.Previous));
        if (screen.Next != null)
            panel.Button(0, "Далее →", new(screen.Next));
        if (view.Details || view.Characters)
            panel.Button(0, "К профилю", new(profile));

        var row = view.Details || view.Characters ? 1 : 0;
        if (screen.MoreRoles && !view.Details)
            panel.Button(row, "Время по ролям", new(profile with { Details = true }));
        if (screen.MoreCharacters && !view.Characters)
            panel.Button(row, "Персонажи", new(profile with { Characters = true }));

        panel.Button(row, "Допуск к ролям", new(new("profile/roles", "Роли с требованиями по времени", Back: view)), ButtonStyle.Primary);
        if (view.Details || view.Characters)
            return panel;
        panel.Button(1, "Мои раунды", new(new("rounds/self", "История раундов", Back: view)));
        panel.Button(1, "Мой ахелп", new(new("tickets/self", "Моё обращение", Back: view)));
        panel.Button(1, "Наказания", new(new("penalties/self", "Мои наказания", Back: view)));
        if (rights.Tickets)
            panel.Button(2, "К очереди", new(NexusView.Queue()), ButtonStyle.Success);
        if (preferences is { Available: true } || rights.Tickets)
            panel.Button(2, "Уведомления", new(NexusAlerts.Settings(view)));
        panel.Button(2, "Мой доступ", new(new("status", "Мой доступ", Back: view)));
        StaffTools(panel, view, rights, 3);
        return panel;
    }

    private static void StaffTools(NexusPanel panel, NexusView view, NexusAccess rights, int row)
    {
        if (rights.Profiles)
            panel.Button(row, "Найти игрока", new(view, "find"));
        else if (rights.Penalties)
            panel.Button(row, "Наказания игрока", new(view, "penalty-lookup"));
        if (rights.Logs)
            panel.Button(row, "Журнал", new(new("staff/logs", "Игровой журнал",
                $"round={view.Round}", Back: view, Round: view.Round, Instance: view.Instance)));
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
            Version = Text(ticket, "version"),
            Online = Property(ticket, "online").ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, _ => null },
            OpenedAt = DateTimeOffset.TryParse(Text(ticket, "openedAt"), CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var opened) ? opened : null,
            Query = $"ticket={id}&player={player:D}" };
    }

    private static void Queue(NexusPanel panel, NexusView view, JsonElement[] rows, NexusAccess rights, NexusPreferences? preferences)
    {
        foreach (var (filter, title) in new[] { ("active", "Активные"), ("waiting", "Ждут"), ("open", "Свободные"), ("mine", "Мои") })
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
                Back: view, Instance: view.Instance, Round: view.Round, Player: target, Ticket: id, ActorKey: view.ActorKey);
            var status = Property(item, "waiting").ValueKind == JsonValueKind.True ? " · ждёт ответа" : "";
            tickets.Add(($"№{id} · {Text(item, "playerName")}{status}", new(detail)));
        }
        panel.Menu(1, "Открыть обращение", tickets);
        var tools = new List<(string, NexusStep)>();
        if (rights.Profiles)
            tools.Add(("Найти игрока", new(view, "find")));
        else if (rights.Penalties)
            tools.Add(("Наказания игрока", new(view, "penalty-lookup")));
        tools.Add(("По номеру обращения", new(view, "ticket-number")));
        tools.Add(("Закрытые обращения", new(NexusView.Queue("closed"))));
        if (rights.Logs)
            tools.Add(("Журнал событий", new(new("staff/logs", "Игровой журнал", $"round={view.Round}",
                Back: view, Round: view.Round, Instance: view.Instance, ActorKey: view.ActorKey))));
        if (rights.Metrics)
            tools.Add(("Сводка по обращениям", new(new("staff/ticket-metrics", "Дежурство за раунд", Back: view))));
        panel.Menu(2, tools.Count > 2 ? "Поиск, закрытые и инструменты" : "По номеру или из закрытых", tools);
        if (preferences != null && rights.Tickets)
            panel.Button(4, preferences.DutyUntil == null ? "Уведомления" : "На смене",
                new(NexusAlerts.Settings(view)), preferences.DutyUntil == null ? ButtonStyle.Secondary : ButtonStyle.Success);
    }

    private static void Ticket(NexusPanel panel, NexusView view, JsonElement ticket, NexusAccess rights, JsonElement[] history)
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
            {
                panel.Button(0, "Взять", new(view, "claim"), ButtonStyle.Success);
                if (Property(ticket, "canAcknowledge").ValueKind == JsonValueKind.True)
                    panel.Button(1, "Взять и подтвердить", new(view, "acknowledge"));
            }
            panel.Button(0, "Ответить игроку", new(view, "reply"), ButtonStyle.Primary);
            panel.Button(0, "Для админов", new(view, "comment"));
            if (mine)
            {
                panel.Button(0, "Закрыть", new(view, "close"), ButtonStyle.Danger);
                tools.Add(("Передать", new(view, "assign")));
                tools.Add(("Освободить", new(view, "release")));
            }
            else if (Property(ticket, "canAssign").ValueKind == JsonValueKind.True)
                tools.Add(("Назначить", new(view, "assign")));
        }

        if (rights.Profiles)
            panel.Button(1, "Профиль игрока", new(StaffProfile(target, view)));
        else if (rights.Penalties)
            panel.Button(1, "Наказания игрока", new(new("staff/penalties", "Наказания", $"player={target:D}",
                Player: target, Back: view, Instance: view.Instance, ActorKey: view.ActorKey)));
        if (rights.Logs)
        {
            var logs = PlayerLogs(view, target);
            panel.Button(1, "События игрока", new(logs));
            if (view.OpenedAt is { } time)
                tools.Add(("Журнал за ±5 минут от ахелпа", new(NexusLogs.LogAt(logs, time))));
        }
        var longMessages = LongMessages(view, ticket, history).ToArray();
        tools.InsertRange(0, longMessages);
        if (history.Length != 0)
            tools.Add(("Скачать TXT", new(view, "export")));
        if (tools.Count == 1)
            panel.Button(2, tools[0].Item1, tools[0].Item2);
        else
            panel.Menu(2, longMessages.Length > 0 ? "Читать целиком и другие действия" :
                mine ? "Передача и другие действия" : "Другие действия", tools);
    }

    private static NexusView StaffProfile(Guid player, NexusView back) =>
        new("staff/profile", "Профиль игрока", $"player={player:D}", Back: back, Player: player, Round: back.Round,
            Instance: back.Instance, OpenedAt: back.OpenedAt, ActorKey: back.ActorKey);

    private static NexusView PlayerLogs(NexusView view, Guid player) =>
        new("staff/logs", $"События · {NexusPanel.Limit(view.Account, 55)}",
            $"player={player:D}&round={view.Round}", Back: view, Player: player, Round: view.Round,
            Account: view.Account, Instance: view.Instance, OpenedAt: view.OpenedAt, ActorKey: view.ActorKey);

    private static void Staff(NexusPanel panel, NexusView view, NexusAccess rights, JsonElement data)
    {
        if (view.Player is not { } player)
            return;

        if (rights.Profiles)
            panel.Button(0, "Заметки", new(new("staff/notes", "Заметки", view.Query, Back: view,
                Instance: view.Instance, Player: player, Account: view.Account, ActorKey: view.ActorKey)));
        if (rights.Penalties)
            panel.Button(0, "Наказания", new(new("staff/penalties", "Наказания", view.Query, Back: view,
                Instance: view.Instance, Player: player, Account: view.Account, ActorKey: view.ActorKey)));
        if (rights.Logs)
            panel.Button(0, "События игрока", new(PlayerLogs(view, player)));
        if (NexusRecords.Can(data, "notes", rights.NotesWrite))
            panel.Button(1, "Добавить заметку", new(view, "add-note"), ButtonStyle.Primary);
        if (rights.Tickets && view.Back?.Route != "tickets/history")
            panel.Button(1, "Ахелп игрока", new(new("tickets/history", "Обращение", view.Query, Back: view,
                Player: player, Instance: view.Instance, ActorKey: view.ActorKey)));

        NexusStaffProfile.Controls(panel, view, data);
    }

    private static void Roles(NexusPanel panel, NexusView view, JsonElement[] rows)
    {
        var staff = view.Route == "staff/roles";
        var choices = new List<(string, NexusStep)>();
        foreach (var role in rows)
        {
            var id = Text(role, "id");
            if (string.IsNullOrEmpty(id))
                continue;
            var name = Text(role, "name") ?? "Роль";
            if (staff)
            {
                if (view.Back is { Route: "staff/penalties" } penalties && penalties.Player == view.Player)
                    choices.Add((name, new(penalties, "role-ban", Role: id, RoleName: name)));
            }
            else
                choices.Add((name, new(new("profile/progress", "Допуск по времени",
                    "role=" + Uri.EscapeDataString(id), Back: view))));
        }

        panel.Menu(0, staff ? "Выбрать роль для ограничения" : "Проверить требования роли", choices);
        panel.Button(1, "Найти роль", new(view, "role-search"), ButtonStyle.Primary);
        if (view.Query.Length != 0)
            panel.Button(1, "Все роли", new(view with { Query = "", Page = 0, Slice = 0 }));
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
                "profile/roles" or "staff/roles" => "roles",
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
                var trail = view.Cursors ?? [];
                var current = string.Join("&", view.Query.Split('&').Where(s => s.Length > 0 &&
                    !s.StartsWith("round=", StringComparison.Ordinal)).Prepend($"round={round}"));
                view = view with { Round = round, Query = current };
                next = NexusLogs.Older(view, cursor, count);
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
