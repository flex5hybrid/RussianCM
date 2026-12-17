using System.Text.Json;
using Discord;
using static Content.DiscordBot.Modules.NexusCards;

namespace Content.DiscordBot.Modules;

internal static class NexusStaffProfile
{
    internal const string Author = "RuCM Nexus · Служебный профиль";

    internal static void Controls(NexusPanel panel, NexusView view, JsonElement data)
    {
        if (view.Player == null || view.Details || view.Characters || view.RoundHistory)
            return;

        var detail = view with { Back = view, Slice = 0 };
        if (Property(data, "trackers") is { ValueKind: JsonValueKind.Array } timers &&
            timers.EnumerateArray().Any(timer => Text(timer, "id") != "Overall"))
            panel.Button(3, "Время по ролям", new(detail with { Details = true }));
        if (Property(data, "characters") is { ValueKind: JsonValueKind.Array } characters && characters.GetArrayLength() > 0)
            panel.Button(3, "Персонажи", new(detail with { Page = 0, Characters = true }));
        if (Property(data, "rounds") is { ValueKind: JsonValueKind.Array } rounds && rounds.GetArrayLength() > 0)
            panel.Button(3, "История раундов", new(detail with { RoundHistory = true }));
    }

    internal static NexusPanel Detail(NexusView view, JsonElement data, NexusAccess rights)
    {
        if (!rights.Profiles || view.Player is not { } player ||
            !Guid.TryParse(Text(data, "player"), out var target) || target != player)
            throw new NexusNotice("Доступ к профилю изменился. Найди игрока ещё раз.", NexusView.Home);

        if (view.RoundHistory)
            return Rounds(view, data, rights, player);

        var screen = NexusProfileCard.Create(view, data, "");
        var panel = new NexusPanel(screen.Card);
        Navigation(panel, view, screen.Previous, screen.Next);
        return panel;
    }

    private static NexusPanel Rounds(NexusView view, JsonElement data, NexusAccess rights, Guid player)
    {
        var all = Property(data, "rounds");
        if (all.ValueKind != JsonValueKind.Array)
            throw new JsonException();
        var count = all.GetArrayLength();
        var more = Property(data, "hasMoreRounds").ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => count == NexusProfileCard.PageSize,
        };
        var slice = NexusProfileCard.Paginate(view, count, more);
        var rounds = all.EnumerateArray().Skip(slice.Offset).Take(NexusProfileCard.SliceSize).ToArray();
        var title = $"История раундов · {view.Account}";
        var card = rounds.Length == 0
            ? new EmbedBuilder().WithColor(new Color(0x28A99C)).WithTitle(NexusLabels.SafeText(title, 140))
                .WithDescription("Более ранних раундов с участием игрока нет.")
            : Build("rounds/self", title, JsonSerializer.SerializeToElement(new { rounds }), slice.Number).ToEmbedBuilder();
        var panel = new NexusPanel(card.WithAuthor(Author).Build());
        if (rights.Logs)
        {
            panel.Menu(0, "Открыть события игрока", rounds.Where(row => NexusWorkspace.Int(row, "round") > 0).Select(row =>
            {
                var round = NexusWorkspace.Int(row, "round");
                var logs = new NexusView("staff/logs", $"События · {NexusPanel.Limit(view.Account, 55)}",
                    $"player={player:D}&round={round}", Back: view, Player: player, Account: view.Account,
                    Round: round, Instance: view.Instance, ActorKey: view.ActorKey);
                return ($"Раунд №{round} · {Planet(Text(row, "planet"))}", new NexusStep(logs));
            }));
        }
        Navigation(panel, view, slice.Previous, slice.Next);
        return panel;
    }

    private static void Navigation(NexusPanel panel, NexusView view, NexusView? previous, NexusView? next)
    {
        if (previous != null)
            panel.Button(1, view.RoundHistory ? "← Новее" : "← Назад", new(previous));
        if (next != null)
            panel.Button(1, view.RoundHistory ? "Старее →" : "Далее →", new(next));
        panel.Button(1, "К профилю", new(view.Back ?? view with
        {
            Details = false, Characters = false, RoundHistory = false, Page = 0, Slice = 0,
        }));
    }
}
