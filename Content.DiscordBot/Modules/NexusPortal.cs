using System.Globalization;
using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusCards;
using static Content.DiscordBot.Modules.NexusLabels;
using static Content.DiscordBot.Modules.NexusWorkspace;

namespace Content.DiscordBot.Modules;

internal static class NexusPortal
{
    private static readonly (string Key, string Name)[] Topics =
    [
        ("rules", "Правила RuCM"), ("guide", "Учебные материалы GOVFOR"), ("news", "Обновления проекта"),
    ];

    internal static IEnumerable<(string, NexusStep)> Sections(NexusView view) =>
        Topics.Select(t => (t.Name, new NexusStep(new("project", t.Name, "section=" + t.Key, Back: view))));

    internal static NexusPanel Render(NexusView view, JsonElement data) => view.Route switch
    {
        "profile/activity" => Activity(view, data),
        "profile/career" => Career(view, data),
        "profile/character" => Character(view, data),
        "project" => Library(view, data),
        _ => throw new JsonException(),
    };

    private static EmbedBuilder Card(string section, string title) =>
        new EmbedBuilder().WithAuthor($"RuCM Nexus · {section}").WithTitle(SafeText(title, 200))
            .WithColor(new Color(0x28A99C));

    private static void Nav(NexusPanel panel, NexusView view, bool refresh = true)
    {
        var label = view.Back?.Route switch
        {
            "project" => "К списку",
            "profile/career" => "К карьере",
            "profile/progress" => "К условиям роли",
            "profile/self" when view.Back.Characters => "К персонажам",
            _ => "К профилю",
        };
        panel.Button(4, label, new(view.Back ?? NexusView.Profile));
        if (refresh)
            panel.Button(4, "Обновить", new(view));
    }

    private static IEnumerable<JsonElement> Rows(JsonElement data, string key) =>
        Property(data, key) is { ValueKind: JsonValueKind.Array } rows ? rows.EnumerateArray() : [];

    private static long? Seconds(JsonElement row, string key = "seconds") =>
        Property(row, key) is { ValueKind: JsonValueKind.Number } v && v.TryGetInt64(out var t) ? Math.Max(0, t) : null;

    private static string Time(long seconds) => seconds switch
    {
        < 60 => $"{seconds} с",
        < 3600 => $"{seconds / 60} мин",
        _ => $"{seconds / 3600} ч {seconds / 60 % 60:00} мин",
    };

    internal static string Bar(int percent)
    {
        var n = Math.Clamp(percent, 0, 100);
        var filled = n / 10;
        return new string('▰', filled) + new string('▱', 10 - filled) + $"  **{n}%**";
    }

    private static NexusPanel Activity(NexusView view, JsonElement data)
    {
        var length = Int(data, "days");
        var all = Rows(data, "timeline").ToArray();
        if (length is not (7 or 30) || all.Length != 2 * length)
            throw new JsonException();
        var current = all[length..];
        var previous = all[..length];
        var recorded = current.Where(row => Seconds(row) != null).ToArray();
        var seconds = recorded.Sum(row => Seconds(row) ?? 0);
        var rounds = current.Sum(row => Int(row, "rounds"));
        var change = rounds - previous.Sum(row => Int(row, "rounds"));
        var card = Card("Моя статистика", $"За последние {length} дней");
        var summary = $"Завершённых раундов с твоим участием **{rounds}**";
        if (recorded.Length > 0)
            summary += $"\nВ игре **{Time(seconds)}** · активных дней **{recorded.Count(row => Seconds(row) > 0)}**";
        card.WithDescription(summary);
        var comparison = $"Раунды **{change:+0;-0;0}**";
        if (all.All(row => Seconds(row) != null))
        {
            var delta = seconds - previous.Sum(row => Seconds(row) ?? 0);
            comparison += $"\nВремя **{(delta < 0 ? "−" : delta > 0 ? "+" : "")}{Time(Math.Abs(delta))}**";
        }
        card.AddField($"К предыдущим {length} дням", comparison);
        if (recorded.Length > 0)
        {
            var peak = Math.Max(1, recorded.Max(row => Seconds(row)!.Value));
            var chart = string.Concat(current.Select(row => Seconds(row) is { } t
                ? t == 0 ? '·' : "▁▂▃▄▅▆▇█"[(int)Math.Clamp(Math.Ceiling(t * 8d / peak) - 1, 0, 7)] : '–'));
            var best = recorded.MaxBy(row => Seconds(row))!;
            var high = DateOnly.TryParse(Text(best, "date"), CultureInfo.InvariantCulture, out var date)
                ? $"{date:dd.MM} · {Time(Seconds(best)!.Value)}" : Time(Seconds(best)!.Value);
            var info = seconds > 0 ? "Пик игры " + high : "Игровое время пока не накоплено.";
            if (recorded.Length != current.Length)
            {
                var since = DateOnly.TryParse(Text(recorded[0], "date"), CultureInfo.InvariantCulture, out var first)
                    ? $" с {first:dd.MM}" : "";
                info += $"\nЗамеры{since} за {recorded.Length} из {length} дней. Прочерк означает пропуск.";
            }
            card.AddField("Время по дням", $"\u0060{chart}\u0060\n{info}");
        }
        else
            card.AddField("Время по дням", "В этом периоде ещё нет замеров. Они появятся после сохранения игровых таймеров.");
        var top = Rows(data, "favorites").Take(3).Select(row =>
            $"{SafeText(Tracker(Text(row, "id"), Text(row, "name")), 88)} · **{Time(Seconds(row) ?? 0)}**").ToArray();
        if (top.Length > 0)
            card.AddField("Любимые роли за всё время", string.Join("\n", top));
        card.WithFooter("Дни по Москве, включая сегодня. Раунды считаются по дате старта.");
        var panel = new NexusPanel(card.Build());
        foreach (var days in new[] { 7, 30 })
            panel.Button(0, $"{days} дней", new(view with { Query = $"days={days}" }),
                days == length ? ButtonStyle.Primary : ButtonStyle.Secondary);
        panel.Button(1, "Мои раунды", new(new("rounds/self", "Мои раунды", Back: view)));
        panel.Button(1, "Время по ролям", new(NexusView.Profile with { Details = true, Back = view }));
        Nav(panel, view);
        return panel;
    }

    private static NexusPanel Career(NexusView view, JsonElement data)
    {
        var card = Card("Моя карьера", "Какие роли попробовать")
            .WithDescription($"По времени и допуску подходят **{Int(data, "readyCount")}** · В процессе **{Int(data, "pendingCount")}**");
        var choices = new List<(string, NexusStep)>();
        foreach (var (section, label) in new[] { ("next", "Ближайшие цели"), ("ready", "Можно попробовать"),
                     ("review", "Нужен отдельный допуск") })
        {
            var lines = new List<string>();
            foreach (var row in Rows(data, section).Take(3))
            {
                var name = Text(row, "name");
                var id = Text(row, "id");
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(id))
                    continue;
                var info = SafeText(name, 80);
                if (section == "next")
                {
                    if (Property(row, "access").ValueKind == JsonValueKind.False)
                        info += " · нужен допуск";
                    info += "\n" + Bar(Int(row, "percent"));
                }
                else if (section == "ready" && Seconds(row, "played") == 0)
                    info += " · новая для тебя";
                lines.Add(info);
                choices.Add((name, new(new("profile/progress", "Условия роли",
                    "role=" + Uri.EscapeDataString(id), Back: view))));
            }
            if (lines.Count > 0)
                card.AddField(label, string.Join("\n", lines));
        }
        if (choices.Count == 0)
            card.AddField("Подборка пуста", "Проверь каталог должностей для этого сервера.");
        card.WithFooter("Прогресс — среднее по таймерам. При входе игра дополнительно проверит персонажа, квалификацию, ограничения и места.");
        var panel = new NexusPanel(card.Build());
        panel.Menu(0, "Условия роли и напоминания", choices);
        panel.Button(1, "Все требования", new(new("profile/roles", "Допуск к ролям", Back: view)), ButtonStyle.Primary);
        panel.Button(1, "Заявки", new(NexusCases.List(view, false)));
        panel.Button(2, "Курсы GOVFOR", new(new("project", "Курсы GOVFOR", "section=guide", Back: view)));
        Nav(panel, view);
        return panel;
    }

    internal static bool HasCharacters(JsonElement data) => Rows(data, "characters").Any(row => Int(row, "id") > 0);

    internal static void CharacterMenu(NexusPanel panel, NexusView view, JsonElement data)
    {
        var all = Rows(data, "characters").ToArray();
        var start = Math.Min(view.Slice, Math.Max(0, all.Length - 1) / 5) * 5;
        panel.Menu(2, "Открыть карточку персонажа", all.Skip(start).Take(5).Where(row => Int(row, "id") > 0)
            .Select(row =>
            {
                var slot = Int(row, "slot");
                var id = Int(row, "id");
                var marker = Property(row, "selected").ValueKind == JsonValueKind.True ? "★ " : "";
                var character = new NexusView("profile/character", "Персонаж", $"slot={slot}&id={id}",
                    Back: view, Instance: view.Instance, ActorKey: view.ActorKey, Selected: new(id, "character"));
                return ($"{marker}{slot + 1} · {Text(row, "name")}", new NexusStep(character));
            }));
    }

    private static string Shade(string? hex)
    {
        if (hex?.TrimStart('#') is not { Length: >= 6 } code ||
            !int.TryParse(code[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return "";
        var (red, green, blue) = (rgb >> 16, rgb >> 8 & 255, rgb & 255);
        var palette = new (int R, int G, int B, string Name)[]
        {
            (20,18,17,"чёрный"), (80,46,31,"каштановый"), (120,83,50,"карий"), (191,101,53,"рыжий"),
            (222,192,138,"светло-русый"), (243,233,200,"блонд"), (205,205,205,"серебристый"),
            (128,128,128,"серый"), (242,244,245,"белый"), (63,102,68,"зелёный"), (33,67,144,"синий"),
            (48,154,156,"бирюзовый"), (98,128,118,"серо-зелёный"), (86,52,21,"тёмно-карий"),
            (105,177,217,"голубой"), (179,52,54,"красный"), (124,69,155,"фиолетовый"),
        };
        return palette.MinBy(c => Math.Pow(c.R - red, 2) + Math.Pow(c.G - green, 2) + Math.Pow(c.B - blue, 2)).Name;
    }

    private static NexusPanel Character(NexusView view, JsonElement data)
    {
        if (view.Selected == null || Int(data, "id") != view.Selected.Id)
            throw new NexusNotice("Слот изменился. Снова выбери персонажа.", view.Back);
        var card = Card("Персонаж", Text(data, "name") ?? "Без имени");
        var overview = new List<string> { SafeText(Species(Text(data, "species")), 42) };
        if (Int(data, "age") > 0)
            overview.Add($"Возраст {Int(data, "age")}");
        if (Property(data, "selected").ValueKind == JsonValueKind.True)
            overview.Add("★ Выбран в игре");
        card.WithDescription(string.Join(" · ", overview));
        var appearance = new List<string>();
        foreach (var (key, label) in new[] { ("hair", "Причёска"), ("facialHair", "На лице") })
            if (Text(data, key) is { Length: > 0 } value)
                appearance.Add(label + " · " + SafeText(value, 80));
        foreach (var (key, label) in new[] { ("hairColor", "Цвет волос"), ("eyeColor", "Цвет глаз") })
            if (Shade(Text(data, key)) is { Length: > 0 } color)
                appearance.Add(label + " · " + color);
        if (appearance.Count > 0)
            card.AddField("Внешность", string.Join("\n", appearance));
        var jobs = Rows(data, "jobs").Where(j => j.ValueKind == JsonValueKind.String)
            .Take(3).Select(j => SafeText(j.GetString(), 90)).ToArray();
        if (jobs.Length > 0)
            card.AddField("Предпочтения ролей", string.Join(" · ", jobs));
        var content = new[] { Text(data, "summary"), Text(data, "description"), Text(data, "biography") }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct().ToArray();
        var body = string.Join("\n\n", content);
        var parts = new List<string>();
        for (var start = 0; start < body.Length;)
        {
            var n = Math.Min(460, body.Length - start);
            if (char.IsHighSurrogate(body[start + n - 1]))
                n--;
            if (n <= 0)
                break;
            parts.Add(body.Substring(start, n));
            start += n;
        }
        var index = Math.Min(view.Slice, Math.Max(0, parts.Count - 1));
        card.AddField(parts.Count > 1 ? $"Описание и биография · {index + 1}/{parts.Count}" : "Описание и биография",
            parts.Count == 0 ? "Добавь описание в редакторе персонажа в игре." : SafeText(parts[index], 1000, multiline: true));
        var portrait = Portrait(data);
        if (portrait != null)
            card.WithThumbnailUrl("attachment://nexus-portrait.png").WithFooter("Игровой портрет · Упрощённый вид без экипировки");
        var panel = new NexusPanel(card.Build()) { Portrait = portrait };
        if (index > 0)
            panel.Button(0, "← Назад", new(view with { Slice = index - 1 }));
        if (index < parts.Count - 1)
            panel.Button(0, "Далее →", new(view with { Slice = index + 1 }));
        Nav(panel, view);
        return panel;
    }

    private static byte[]? Portrait(JsonElement data)
    {
        if (Text(data, "portrait") is not { Length: > 0 and < 120000 } png)
            return null;
        var buffer = new byte[png.Length];
        if (!Convert.TryFromBase64String(png, buffer, out var size) || size < 24 ||
            !buffer.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }))
            return null;
        return buffer[..size];
    }

    private static NexusPanel Library(NexusView view, JsonElement data)
    {
        var section = Text(data, "section");
        var title = Topics.FirstOrDefault(t => t.Key == section).Name ?? throw new JsonException();
        var article = Text(data, "id");
        var page = Int(data, "page");
        if (article != null)
        {
            var pages = Int(data, "pages");
            var doc = Card(title, Text(data, "title") ?? title)
                .WithDescription(SafeText(Text(data, "text"), 3700, multiline: true))
                .WithFooter($"Страница {page + 1} из {pages} · Из ресурсов игры");
            var reader = new NexusPanel(doc.Build());
            reader.Menu(2, "Связанные материалы", Rows(data, "related").Take(12)
                .Where(row => Text(row, "id") is { Length: > 0 })
                .Select(row => (Text(row, "title") ?? "Материал", new NexusStep(view with
                {
                    Page = 0, Query = $"section={section}&id={Uri.EscapeDataString(Text(row, "id")!)}",
                }))));
            if (page > 0)
                reader.Button(0, "← Назад", new(view with { Page = page - 1 }));
            if (page + 1 < pages && page < 199)
                reader.Button(0, "Далее →", new(view with { Page = page + 1 }));
            if (Uri.TryCreate(Text(data, "link"), UriKind.Absolute, out var link) &&
                link.Scheme == "https" && link.Host == "github.com" && link.UserInfo.Length == 0 &&
                link.AbsolutePath.StartsWith("/flex5hybrid/RussianCM/pull/", StringComparison.OrdinalIgnoreCase))
                reader.Link(1, "Изменение на GitHub", link);
            Nav(reader, view, refresh: false);
            return reader;
        }

        var results = Rows(data, "items").Take(5).ToArray();
        var total = Int(data, "total");
        var listing = Card("Материалы проекта", title);
        var lines = results.Select((row, i) => $"**{i + 1}**  {SafeText(Text(row, "title"), 140)}");
        listing.WithDescription(results.Length > 0 ? string.Join("\n\n", lines) : "Ничего не найдено. Попробуй другое слово или раздел.")
            .WithFooter($"Стр. {page + 1} · Всего {total} · Из ресурсов игры");
        var panel = new NexusPanel(listing.Build());
        panel.Menu(0, "Открыть материал", results.Select((row, i) =>
        {
            var query = $"section={section}&id={Uri.EscapeDataString(Text(row, "id") ?? "")}";
            return ($"{i + 1} · {Text(row, "title")}", new NexusStep(view with { Page = 0, Back = view, Query = query }));
        }));
        panel.Button(1, "Поиск", new(view, "project-search"), ButtonStyle.Primary);
        if (view.Query.Contains("&q=", StringComparison.Ordinal))
            panel.Button(1, "Сбросить поиск", new(view with { Page = 0, Query = $"section={section}" }));
        if (page > 0)
            panel.Button(1, "← Назад", new(view with { Page = page - 1 }));
        if ((page + 1) * 5 < total && page < 199)
            panel.Button(1, "Далее →", new(view with { Page = page + 1 }));
        panel.Menu(2, "Другие разделы", Sections(view.Back ?? NexusView.Profile).Where(p => p.Item1 != title));
        Nav(panel, view, refresh: false);
        return panel;
    }
}
