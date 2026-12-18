using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusCards;
using static Content.DiscordBot.Modules.NexusLabels;
using static Content.DiscordBot.Modules.NexusWorkspace;

namespace Content.DiscordBot.Modules;

internal static class NexusLive
{
    private const int PageSize = 25;
    private const int SliceSize = 5;

    internal static NexusView Server(NexusView parent) => new("server/live", "Сервер", Back: parent,
        Instance: parent.Instance, ActorKey: parent.ActorKey);

    internal static void JobButton(NexusPanel panel, int row, NexusView view, NexusPreferences prefs,
        string jobId, string jobName)
    {
        if (!prefs.Available)
            return;
        if (prefs.Watch?.Job == jobId)
            panel.Button(row, "Не ждать место", new(view, "watch-job-off"));
        else
            panel.Button(row, prefs.Watch?.Job == null ? "Ждать место" : "Сменить ожидание",
                new(view, "watch-job", Role: jobId, RoleName: jobName));
    }

    internal static string Summary(NexusWatch? watch)
    {
        var settings = new List<string>();
        if (watch?.Round == true)
            settings.Add("Начало каждого раунда");
        if (watch?.Map != null)
            settings.Add($"Карта · **{SafeText(watch.MapName, 70)}**");
        if (watch?.Job != null)
            settings.Add($"Место · **{SafeText(watch.JobName, 70)}**");
        return settings.Count == 0 ? "Выбери событие, и я напишу тебе в Discord." : string.Join("\n", settings);
    }

    internal static NexusPanel Render(NexusView view, JsonElement data, NexusPreferences prefs)
    {
        var maps = view.Route == "server/maps";
        var catalog = maps || view.Route == "server/jobs";
        var source = Property(data, maps ? "maps" : "jobs");
        var rows = source.ValueKind == JsonValueKind.Array ? source.EnumerateArray().ToArray() : [];
        var slice = Math.Clamp(view.Slice, 0, Math.Max(0, rows.Length - 1) / SliceSize);
        var start = slice * SliceSize;
        var page = rows.Skip(start).Take(SliceSize).ToArray();
        var first = view.Page * PageSize + start;
        var total = Int(data, "total");
        var card = new EmbedBuilder().WithAuthor("RuCM Nexus · Сервер").WithColor(new Color(0x28A99C));
        if (catalog)
        {
            var prompt = maps ? "Карта" : "Свободное место";
            var hint = maps ? "Напишу, когда начнётся раунд на выбранной карте."
                : "Напишу, когда для тебя откроется место при позднем входе. Один раз за раунд.";
            var current = maps ? prefs.Watch?.MapName : prefs.Watch?.JobName;
            card.WithTitle(prompt).WithDescription(!prefs.Available ? "Личные уведомления пока отключены."
                : hint + (current == null ? "" : $"\nВыбрано · **{SafeText(current, 72)}**\nНовый выбор заменит прежний."));
        }
        else
        {
            var phase = Text(data, "phase");
            var running = phase == "round";
            var number = Int(data, "round");
            var stage = phase switch
            {
                "round" => $"Раунд №{number}",
                "end" => $"Раунд №{number} завершён",
                _ => "Сбор в лобби",
            };
            var capacity = Int(data, "capacity");
            var time = Math.Max(0, Int(data, "seconds")) / 60;
            var duration = time >= 60 ? $"{time / 60} ч {time % 60} мин" : time == 0 ? "<1 мин" : $"{time} мин";
            var online = capacity > 0 ? $"{Int(data, "online")} из {capacity}" : $"{Int(data, "online")}";
            var mode = Text(data, "mode");
            var map = Text(data, "mapName");
            card.WithTitle(map == null ? stage : SafeText(map, 90))
                .WithDescription((map == null ? "" : $"**{stage}** · ") +
                    (mode == null ? "Режим не объявлен" : SafeText(mode, 80)) +
                    $"\nВ сети **{online}**" + (running ? $" · Идёт {duration}" : ""));
            if (!running)
                card.WithColor(new Color(0x8496AC));
        }

        var heading = maps ? "Карты в ротации" : catalog ? "Должности" : "Места для позднего входа";
        if (page.Length > 0)
        {
            var lines = page.Select(item =>
            {
                var name = SafeText(Text(item, "name"), 80);
                if (maps || Property(item, "open").ValueKind != JsonValueKind.True)
                    return name;
                var free = Property(item, "slots").ValueKind == JsonValueKind.Null ? "∞" : Int(item, "slots").ToString();
                return $"**{free}**  ·  {name}";
            });
            var range = total > page.Length ? $" · {first + 1}–{first + page.Length} из {total}" : "";
            card.AddField(heading + range, string.Join("\n", lines));
        }
        else
        {
            var empty = view.Page > 0 ? "Список изменился. Вернись в начало."
                : maps ? "Ротация карт пока пуста."
                : catalog ? "Ничего не найдено. Попробуй другое название."
                : Text(data, "phase") != "round" ? "Места появятся после старта раунда."
                : Property(data, "joining").ValueKind != JsonValueKind.True ? "Поздний вход сейчас закрыт."
                : "Сейчас нет подходящих мест для твоего персонажа.";
            card.AddField(heading, empty);
        }

        if (!catalog && prefs.Available)
            card.AddField("Уведомления", Summary(prefs.Watch));
        if (!maps && page.Any(item => Property(item, "open").ValueKind == JsonValueKind.True))
            card.WithFooter("∞ — без лимита. Места не резервируются. Допуск проверит игра.");

        var panel = new NexusPanel(card.Build());
        if (catalog && prefs.Available)
        {
            var back = view.Back ?? Server(NexusView.Home);
            var options = page.Where(item => Text(item, "id") is { Length: > 0 and <= 120 })
                .Select(item => (Text(item, "name") ?? "—", new NexusStep(back, maps ? "watch-map" : "watch-job",
                    Role: Text(item, "id"), RoleName: Text(item, "name"))));
            panel.Menu(0, maps ? "Выбери карту" : "Выбери должность", options);
        }
        if (view.Page > 0 || slice > 0)
            panel.Button(1, page.Length == 0 ? "В начало" : "Назад", new(page.Length == 0 ? view with { Page = 0, Slice = 0 }
                : slice > 0 ? view with { Slice = slice - 1 } : view with { Page = view.Page - 1, Slice = (PageSize - 1) / SliceSize }));
        if (page.Length > 0 && first + page.Length < total)
            panel.Button(1, "Дальше", new(start + page.Length < rows.Length
                ? view with { Slice = slice + 1 } : view with { Page = view.Page + 1, Slice = 0 }));
        if (view.Route == "server/jobs")
        {
            panel.Button(2, "Найти должность", new(view, "role-search"), ButtonStyle.Primary);
            if (view.Query.Length > 0)
                panel.Button(2, "Все должности", new(view with { Query = "", Page = 0, Slice = 0 }));
        }
        if (!catalog && prefs.Available)
        {
            var watch = prefs.Watch;
            panel.Button(2, watch?.Round == true ? "Не сообщать о старте" : "О старте раунда",
                new(view, watch?.Round == true ? "watch-round-off" : "watch-round-on"),
                watch?.Round == true ? ButtonStyle.Secondary : ButtonStyle.Primary);
            panel.Button(2, watch?.Map == null ? "Ждать карту" : "Сменить карту", new(view with
            {
                Route = "server/maps", Title = "Выбор карты", Back = view, Query = "", Page = 0, Slice = 0,
            }));
            panel.Button(2, watch?.Job == null ? "Ждать место" : "Сменить должность", new(view with
            {
                Route = "server/jobs", Title = "Выбор должности", Back = view, Query = "", Page = 0, Slice = 0,
            }));
            if (watch?.Map != null)
                panel.Button(3, "Не ждать карту", new(view, "watch-map-off"));
            if (watch?.Job != null)
                panel.Button(3, "Не ждать место", new(view, "watch-job-off"));
        }
        panel.Button(4, "Вернуться", new(view.Back ?? NexusView.Home));
        panel.Button(4, "Обновить", new(view));
        return panel;
    }
}
