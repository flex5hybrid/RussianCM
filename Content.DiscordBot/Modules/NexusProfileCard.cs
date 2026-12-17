using System.Text;
using System.Text.Json;
using Discord;

namespace Content.DiscordBot.Modules;

internal static class NexusProfileCard
{
    private const int TrackerPageSize = 25;
    private const int CharacterLimit = 12;
    private const int FieldLimit = 1000;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Embed Build(JsonElement payload, int page, string avatarUrl)
    {
        var profile = payload.Deserialize<Profile>(JsonOptions) ?? throw new JsonException("Missing Nexus profile.");
        var card = new EmbedBuilder()
            .WithTitle("Игровой профиль")
            .WithDescription(SafeText(profile.Account, 80))
            .WithThumbnailUrl(avatarUrl)
            .WithColor(new Color(0x5979CF));

        var trackers = profile.Trackers ?? [];
        var overall = trackers.FirstOrDefault(tracker => tracker.Id == "Overall");
        if (overall != null)
            card.AddField("Общее время", Duration(overall.Seconds), inline: true);

        var activity = trackers.Where(tracker => tracker.Id != "Overall")
            .Select(tracker => $"• {SafeText(tracker.Id, 45)} · {Duration(tracker.Seconds)}").ToArray();
        if (activity.Length > 0)
            AddList(card, "Время по ролям и категориям", activity);
        else if (overall == null)
            card.AddField("Время по ролям и категориям", "На этой странице записей нет.");

        var characters = profile.Characters ?? [];
        if (page == 0)
        {
            var names = characters.Take(CharacterLimit)
                .Select(character => $"• {SafeText(character.Name, 38)} · {SafeText(character.Species, 18)}")
                .ToList();
            if (characters.Length > CharacterLimit)
                names.Add($"Ещё персонажей: {characters.Length - CharacterLimit}");
            AddList(card, "Персонажи", names.Count > 0 ? names : ["Персонажи ещё не созданы."]);
        }

        var pages = Math.Max(1L, (profile.TotalTrackers + (long) TrackerPageSize - 1) / TrackerPageSize);
        card.WithFooter($"Игровое время · страница {page + 1} из {pages}");
        return card.Build();
    }

    private static void AddList(EmbedBuilder card, string title, IEnumerable<string> lines)
    {
        var field = new StringBuilder();
        var heading = title;
        foreach (var line in lines)
        {
            if (field.Length + line.Length + 1 > FieldLimit)
            {
                card.AddField(heading, field.ToString());
                field.Clear();
                heading = $"{title} (продолжение)";
            }

            if (field.Length > 0)
                field.Append('\n');

            field.Append(line);
        }

        if (field.Length > 0)
            card.AddField(heading, field.ToString());
    }

    private static string SafeText(string? value, int limit)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "—";

        var text = string.Concat(value.EnumerateRunes().Take(limit)
            .Select(rune => Rune.IsControl(rune) || Rune.IsWhiteSpace(rune) ? " " : rune.ToString()));
        return Format.Sanitize(text.Trim());
    }

    private static string Duration(long seconds)
    {
        var minutes = Math.Max(0, seconds) / 60;
        return $"{minutes / 60} ч {minutes % 60:00} мин";
    }

    private sealed record Profile(string? Account, Tracker[]? Trackers, int TotalTrackers, Character[]? Characters);
    private sealed record Tracker(string? Id, long Seconds);
    private sealed record Character(string? Name, string? Species);
}
