using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusLabels;

namespace Content.DiscordBot.Modules;

internal static class NexusProfileCard
{
    internal const int PageSize = 25;
    internal const int SliceSize = 5;
    private const int SlicesPerPage = PageSize / SliceSize;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    internal sealed record Screen(Embed Card, bool MoreRoles, bool MoreCharacters, NexusView? Previous, NexusView? Next);
    internal sealed record Slice(int Offset, int Number, NexusView? Previous, NexusView? Next);

    internal static Slice Paginate(NexusView view, int count, bool morePages)
    {
        var lastSlice = Math.Max(0, count - 1) / SliceSize;
        var slice = Math.Clamp(view.Slice, 0, lastSlice);
        NexusView? previous = slice > 0 ? view with { Slice = slice - 1 } :
            !view.Characters && view.Page > 0 ? view with { Page = view.Page - 1, Slice = SlicesPerPage - 1 } : null;
        NexusView? next = slice < lastSlice ? view with { Slice = slice + 1 } :
            morePages && view.Page < 199 ? view with { Page = view.Page + 1, Slice = 0 } : null;
        return new(slice * SliceSize, (view.Characters ? 0 : view.Page * SlicesPerPage) + slice + 1, previous, next);
    }

    public static Embed Build(JsonElement payload, int page, string avatarUrl) =>
        Build(payload, page, avatarUrl, details: true);

    public static Embed Build(JsonElement payload, int page, string avatarUrl, bool details) =>
        Create(NexusView.Profile with { Page = page, Details = details }, payload, avatarUrl).Card;

    internal static Screen Create(NexusView view, JsonElement payload, string avatarUrl)
    {
        var profile = payload.Deserialize<Profile>(JsonOptions) ?? throw new JsonException("Missing Nexus profile.");
        var trackers = profile.Trackers ?? [];
        var characters = profile.Characters ?? [];
        var roles = trackers.Where(entry => entry.Id != "Overall").OrderByDescending(entry => entry.Seconds).ToArray();
        // Older servers only include Overall on the page containing this tracker.
        var overall = profile.OverallSeconds ?? trackers.FirstOrDefault(entry => entry.Id == "Overall")?.Seconds;
        var summary = new List<string>();
        if (overall != null)
            summary.Add($"**{Duration(overall.Value)}** в игре");
        var staff = view.Route == "staff/profile";
        if (!staff && profile.Linked != null)
            summary.Add(profile.Linked.Value ? "Discord привязан" : "Discord не привязан");

        var card = new EmbedBuilder()
            .WithAuthor(staff ? NexusStaffProfile.Author : "RuCM Nexus · Личный профиль")
            .WithTitle(string.IsNullOrWhiteSpace(profile.Account) ? "Игровой аккаунт" : SafeText(profile.Account, 80))
            .WithColor(new Color(0x28A99C));
        if (summary.Count > 0)
            card.WithDescription(string.Join(" · ", summary));
        if (!staff && !string.IsNullOrWhiteSpace(avatarUrl))
            card.WithThumbnailUrl(avatarUrl);

        var moreRoles = roles.Length > 3 || profile.TotalTrackers > PageSize ||
            roles.Any(entry => RoleLine(entry, 48) != RoleLine(entry, 120));
        var moreCharacters = characters.Length > 2 ||
            characters.Any(person => CharacterLine(person, 34) != CharacterLine(person, 96));
        if (!view.Details && !view.Characters)
        {
            card.AddField("Время по ролям", roles.Length == 0 ? "Время по ролям ещё не записано." :
                string.Join("\n", roles.Take(3).Select(entry => RoleLine(entry, 48))));
            card.AddField($"Персонажи · {characters.Length}", characters.Length == 0 ? "Персонажи ещё не созданы." :
                string.Join("\n", characters.Take(2).Select(person => CharacterLine(person, 34))));
            return new(card.Build(), moreRoles, moreCharacters, null, null);
        }

        // Character slots always arrive together. Timer pages contain 25 raw entries, including Overall.
        // Slice the remaining rows locally so removing Overall cannot skip the end of an API page.
        var count = view.Characters ? characters.Length : roles.Length;
        var morePages = !view.Characters && profile.TotalTrackers > (view.Page + 1) * PageSize;
        var slice = Paginate(view, count, morePages);
        var lines = view.Characters
            ? characters.Skip(slice.Offset).Take(SliceSize).Select(person => CharacterLine(person, 96))
            : roles.Skip(slice.Offset).Take(SliceSize).Select(entry => RoleLine(entry, 120));
        var heading = view.Characters ? "Персонажи" : "Время по ролям";
        card.AddField(heading, count == 0 ? "На этой странице нет записей." : string.Join("\n", lines));

        var total = morePages ? (profile.TotalTrackers + (long) SliceSize - 1) / SliceSize :
            slice.Number + Math.Max(0, count - slice.Offset - 1) / SliceSize;
        if (total > 1)
            card.WithFooter($"Страница {slice.Number} из {total}");

        return new(card.Build(), moreRoles, moreCharacters, slice.Previous, slice.Next);
    }

    private static string RoleLine(Tracker entry, int limit) =>
        $"{SafeText(NexusLabels.Tracker(entry.Id, entry.Name), limit)} · **{Duration(entry.Seconds)}**";

    private static string CharacterLine(Character person, int limit) =>
        $"{(person.Selected ? "★ " : "")}{SafeText(person.Name, limit)} · {SafeText(Species(person.Species), 24)}";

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
    private sealed record Character(string? Name, string? Species, bool Selected = false);
}
