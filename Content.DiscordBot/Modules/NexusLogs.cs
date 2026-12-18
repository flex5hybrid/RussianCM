using System.Globalization;
using System.Text.Json;
using Discord;

namespace Content.DiscordBot.Modules;

// Build all log navigation from the actual SS14 round and event cursor, never from display strings.
internal static class NexusLogs
{
    private static readonly (string Key, string Label)[] Kinds =
    [
        ("Damaged", "Урон"), ("Healed", "Лечение"), ("BulletHit", "Попадание пули"), ("MeleeHit", "Удар"),
        ("Explosion", "Взрыв"), ("Chat", "Чат"), ("Pickup", "Подбор предмета"), ("Drop", "Предмет выброшен"),
        ("InteractUsing", "Использование предмета"), ("AdminMessage", "Сообщения администрации"),
    ];

    private static readonly (string Key, string Label)[] Impacts =
        [("Extreme", "Критические"), ("High", "Высокая важность"), ("Medium", "Средняя важность"), ("Low", "Низкая важность")];

    private static string[] Parts(NexusView view) => view.Query.Split('&', StringSplitOptions.RemoveEmptyEntries);

    private static string? Value(NexusView view, string key) =>
        Parts(view).FirstOrDefault(p => p.StartsWith(key + "=", StringComparison.Ordinal)) is { } pair
            ? Uri.UnescapeDataString(pair[(key.Length + 1)..]) : null;

    internal static NexusView Filter(NexusView view, params (string Key, string? Value)[] edits)
    {
        var query = Parts(view).Where(p => !p.StartsWith("before=", StringComparison.Ordinal) &&
            !edits.Any(e => p.StartsWith(e.Key + "=", StringComparison.Ordinal))).ToList();
        foreach (var (key, value) in edits)
        {
            if (!string.IsNullOrEmpty(value))
                query.Add($"{key}={Uri.EscapeDataString(value)}");
        }

        return view with { Query = string.Join("&", query), Cursors = null, Slice = 0, Page = 0, Selected = null };
    }

    internal static NexusView Search(NexusView view, string text, string round)
    {
        if (round.Length > 0)
        {
            if (!int.TryParse(round, NumberStyles.None, CultureInfo.InvariantCulture, out var n) || n <= 0)
                throw new NexusNotice("Укажи номер раунда целым числом.", view);
            if (n != view.Round)
                view = Filter(view with { Round = n, OpenedAt = null }, ("round", round), ("from", null), ("until", null));
        }
        return Filter(view, ("text", text));
    }

    internal static string Title(NexusView view)
    {
        var title = new List<string> { view.Title };
        if (Value(view, "type") is { } type)
            title.Add(Kinds.FirstOrDefault(k => k.Key == type).Label ?? type);
        if (Value(view, "impact") is { } impact)
            title.Add(Impacts.FirstOrDefault(k => k.Key == impact).Label ?? impact);
        if (Value(view, "from") != null)
            title.Add(Value(view, "until") == null ? "последние события" : "±5 мин от ахелпа");
        if (Value(view, "text") is { } text)
            title.Add($"«{NexusPanel.Limit(text, 28)}»");
        return string.Join(" · ", title);
    }

    internal static void Controls(NexusPanel panel, NexusView view, JsonElement[] rows)
    {
        panel.Button(0, "Искать в журнале", new(view, "log-search"), ButtonStyle.Primary);
        if (Value(view, "text") != null)
            panel.Button(0, "Сбросить поиск", new(Filter(view, ("text", null))));

        var choices = new List<(string, NexusStep)>();
        if (view.OpenedAt is { } at)
        {
            var start = at.AddMinutes(-5).ToString("O", CultureInfo.InvariantCulture);
            var end = at.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture);
            choices.Add(("За 5 минут до и после ахелпа", new(Filter(view, ("from", start), ("until", end)))));
        }

        if (Value(view, "from") != null)
            choices.Add(("За весь раунд", new(Filter(view, ("from", null), ("until", null)))));
        if (Value(view, "type") != null)
            choices.Add(("Все типы событий", new(Filter(view, ("type", null)))));
        if (Value(view, "impact") != null)
            choices.Add(("Любая важность", new(Filter(view, ("impact", null)))));
        if (view.Player != null)
        {
            var all = Value(view, "player") == null;
            choices.Add((all ? "Только этот игрок" : "Весь сервер", new(Filter(view with
            {
                Title = all ? $"События · {NexusPanel.Limit(view.Account, 40)}" : "Журнал сервера",
            }, ("player", all ? view.Player.Value.ToString("D") : null)))));
        }
        foreach (var (key, label) in Kinds)
            choices.Add((label, new(Filter(view, ("type", key)))));
        foreach (var (key, label) in Impacts)
            choices.Add((label, new(Filter(view, ("impact", key)))));
        panel.Menu(1, "Время, тип и важность", choices);

        var detail = new List<(string, NexusStep)>();
        foreach (var row in rows)
        {
            var id = NexusWorkspace.Int(row, "id");
            if (id <= 0 || id == int.MaxValue)
                continue;
            // Seek the selected event even if other events arrive while the user is reading.
            var selected = Filter(view, ("before", (id + 1).ToString(CultureInfo.InvariantCulture))) with
            {
                Back = view, Selected = new NexusSelection(id, "log"),
            };
            detail.Add(($"Событие №{id}", new(selected)));
        }
        panel.Menu(2, "Открыть событие целиком", detail);
    }

    internal static NexusView LogAt(NexusView view, DateTimeOffset openedAt)
    {
        var from = openedAt.AddMinutes(-5).ToString("O", CultureInfo.InvariantCulture);
        var until = openedAt.AddMinutes(5).ToString("O", CultureInfo.InvariantCulture);
        return Filter(view, ("from", from), ("until", until));
    }

    internal static NexusView? Older(NexusView view, int cursor, int count)
    {
        if (cursor <= 0 || count <= 5 || view.Round <= 0)
            return null;

        var clean = Parts(view).Where(p => !p.StartsWith("before=", StringComparison.Ordinal)
            && !p.StartsWith("round=", StringComparison.Ordinal));
        var query = string.Join("&", clean.Prepend($"round={view.Round}&before={cursor}"));
        return view with { Query = query, Slice = 0, Cursors = [.. (view.Cursors ?? []).TakeLast(49), view.Query] };
    }
}
