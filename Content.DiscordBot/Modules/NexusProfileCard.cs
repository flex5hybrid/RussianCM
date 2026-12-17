using System.Text;
using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusLabels;

namespace Content.DiscordBot.Modules;

internal static class NexusProfileCard
{
    private const int TrackerPageSize = 25;
    private const int CharacterLimit = 50;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static Embed Build(JsonElement payload, int page, string avatarUrl) =>
        Build(payload, page, avatarUrl, details: true);

    public static Embed Build(JsonElement payload, int page, string avatarUrl, bool details)
    {
        var profile = payload.Deserialize<Profile>(JsonOptions) ?? throw new JsonException("Missing Nexus profile.");
        var trackers = profile.Trackers ?? [];
        // Older servers only include Overall on the page containing this tracker.
        var overall = profile.OverallSeconds ?? trackers.FirstOrDefault(entry => entry.Id == "Overall")?.Seconds;
        var summary = new List<string>();
        if (overall != null)
            summary.Add($"**{Duration(overall.Value)}** в игре");
        if (profile.Linked != null)
            summary.Add(profile.Linked.Value ? "Discord привязан" : "Discord не привязан");

        var card = new EmbedBuilder()
            .WithAuthor("RuCM Nexus · Личный профиль")
            .WithTitle(string.IsNullOrWhiteSpace(profile.Account) ? "Игровой аккаунт" : SafeText(profile.Account, 80))
            .WithColor(new Color(0x28A99C));
        if (summary.Count > 0)
            card.WithDescription(string.Join(" · ", summary));
        if (!string.IsNullOrWhiteSpace(avatarUrl))
            card.WithThumbnailUrl(avatarUrl);

        var pages = Math.Max(1L, (profile.TotalTrackers + (long) TrackerPageSize - 1) / TrackerPageSize);
        var roles = trackers.Where(entry => entry.Id != "Overall")
            .OrderByDescending(entry => entry.Seconds)
            .Take(details ? TrackerPageSize : 3)
            .Select(entry => $"{SafeText(NexusLabels.Tracker(entry.Id, entry.Name), 48)} · **{Duration(entry.Seconds)}**")
            .ToArray();

        if (roles.Length > 0)
            AddList(card, "Время по ролям", roles);
        else if (page > 0 || pages > 1)
            card.AddField("Время по ролям", "На этой странице нет записей.");
        else
            card.AddField("Время по ролям", "Время по ролям ещё не записано.");

        if (page == 0)
        {
            var characters = profile.Characters ?? [];
            var names = characters.Take(details ? CharacterLimit : 2)
                .Select(character => $"{SafeText(character.Name, 34)} · {SafeText(Species(character.Species), 18)}")
                .ToList();
            if (names.Count < characters.Length)
                names.Add($"Ещё {characters.Length - names.Count}");
            if (names.Count == 0)
                names.Add("Персонажи ещё не созданы.");
            AddList(card, "Персонажи", names);
        }

        if (pages > 1 || page > 0)
            card.WithFooter($"Время по ролям · страница {page + 1} из {pages}");

        return card.Build();
    }

    private static void AddList(EmbedBuilder card, string title, IEnumerable<string> lines)
    {
        var field = new StringBuilder();
        var heading = title;
        foreach (var line in lines)
        {
            if (field.Length + line.Length + 1 > 1024)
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

    private static string Duration(long seconds)
    {
        if (seconds < 60)
            return $"{Math.Max(0, seconds)} с";
        var minutes = seconds / 60;
        return minutes < 60 ? $"{minutes} мин" : $"{minutes / 60} ч {minutes % 60:00} мин";
    }

    private sealed record Profile(string? Account, bool? Linked, long? OverallSeconds, Tracker[]? Trackers,
        int TotalTrackers, Character[]? Characters);
    private sealed record Tracker(string? Id, string? Name, long Seconds);
    private sealed record Character(string? Name, string? Species);
}
