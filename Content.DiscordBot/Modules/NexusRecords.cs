using System.Globalization;
using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusCards;
using static Content.DiscordBot.Modules.NexusWorkspace;

namespace Content.DiscordBot.Modules;

// Selections carry keys only. Re-read the current API page under the caller's current permissions.
internal static class NexusRecords
{
    internal static bool Can(JsonElement data, string name, bool access)
    {
        var scope = Property(data, "canModerate");
        return access && Property(scope, name).ValueKind == JsonValueKind.True;
    }

    internal static void List(NexusPanel panel, NexusView view, JsonElement data, NexusAccess rights, JsonElement[] rows)
    {
        var notes = view.Route == "staff/notes";
        var entries = new List<(string, NexusStep)>();
        foreach (var row in rows)
        {
            var id = Int(row, "id");
            if (id <= 0)
                continue;
            var kind = Text(row, "kind") ?? "";
            var caption = kind switch
            {
                "Watchlist" => "Наблюдение",
                "Message" => "Сообщение",
                "Role" => "Ограничение роли",
                "Ban" or "Server" => "Блокировка",
                "Note" => "Заметка",
                _ => "Запись",
            };
            var selected = view with { Selected = new(id, kind), Back = view };
            entries.Add(($"{caption} №{id}", new(selected)));
        }
        panel.Menu(0, notes ? "Открыть запись" : "Подробности наказания", entries);
        if (view.Player == null)
            return;
        if (notes && Can(data, "notes", rights.NotesWrite))
            panel.Button(1, "Добавить заметку", new(view, "add-note"), ButtonStyle.Primary);
        if (view.Route == "staff/penalties" && Can(data, "bans", rights.Penalties))
        {
            panel.Button(1, "Заблокировать игрока", new(view, "server-ban"));
            panel.Button(1, "Ограничить роль", new(new("staff/roles", "Выбери роль", Back: view,
                Instance: view.Instance, Player: view.Player, Account: view.Account, ActorKey: view.ActorKey)));
        }
    }

    internal static NexusPanel Detail(NexusView view, JsonElement data, NexusAccess access)
    {
        var selected = view.Selected!;
        var key = view.Route switch
        {
            "staff/logs" => "records",
            "staff/notes" => "notes",
            "penalties/self" or "staff/penalties" => "penalties",
            _ => throw new JsonException(),
        };
        var array = Property(data, key);
        if (array.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        var rows = array.EnumerateArray().Where(row => Int(row, "id") == selected.Id &&
            (key == "records" || (Text(row, "kind") ?? "") == selected.Kind)).Take(2).ToArray();
        if (rows.Length != 1)
            throw new NexusNotice("Список изменился. Вернись к записям и выбери нужную заново.", view.Back);

        var row = rows[0];
        var panel = new NexusPanel(NexusCards.Detail(view.Route, data, row));
        if (view.Route == "staff/notes" && view.Player != null && selected.Kind == "Note" &&
            Can(data, "notes", access.NotesWrite) && Property(row, "deleted").ValueKind == JsonValueKind.False &&
            DateTimeOffset.TryParse(Text(row, "lastEditedAt") ?? Text(row, "createdAt"),
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var revision))
        {
            // Prefill only when the entire original fits. Never silently replace a longer note with its preview.
            if (Text(row, "message") is { Length: > 0 and <= 1000 } message)
                panel.Button(0, "Исправить", new(view, "edit-note", message, selected.Id, revision), ButtonStyle.Primary);
            panel.Button(0, "В архив", new(view, "archive-note", NoteId: selected.Id, Revision: revision));
        }
        if (view.Route == "staff/penalties" && view.Player != null && Can(data, "bans", access.Penalties) &&
            Property(row, "canModify").ValueKind == JsonValueKind.True &&
            Property(row, "active").ValueKind == JsonValueKind.True && Text(row, "version") is { Length: > 0 } version)
        {
            var reason = Text(row, "reason");
            var scope = PenaltyScope(row);
            if (reason is { Length: > 0 and <= 1000 })
                panel.Button(0, "Изменить срок", new(view, "edit-ban", reason, selected.Id, Version: version, ExistingPenalty: scope));
            panel.Button(0, "Снять наказание", new(view, "pardon", NoteId: selected.Id, Version: version, ExistingPenalty: scope));
        }
        if (view.Route == "penalties/self")
        {
            NexusCases.AppealButton(panel, view, row, 2);
            Appeal(panel, data, 0);
        }
        panel.Button(1, "К списку", new(view.Back ?? NexusView.Home));
        panel.Button(1, "Обновить", new(view));
        return panel;
    }

    internal static void Appeal(NexusPanel panel, JsonElement data, int row)
    {
        if (Uri.TryCreate(Text(data, "appeal"), UriKind.Absolute, out var link) &&
            link.Scheme == "https" && link.UserInfo.Length == 0 && link.AbsoluteUri.Length <= 512)
            panel.Link(row, "Внешняя форма апелляции", link);
    }
}
