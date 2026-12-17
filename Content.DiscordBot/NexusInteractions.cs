using System.Globalization;
using System.Net;
using System.Text.Json;
using Content.DiscordBot.Modules;
using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using Microsoft.Extensions.DependencyInjection;

namespace Content.DiscordBot;

internal static class NexusInteractions
{
    internal static async Task RegisterAsync(DiscordSocketClient client)
    {
        if (!NexusGateway.TryCreate(out var gateway))
            return;

        var commands = new InteractionService(client);
        var notifications = new NexusSubscriptions(client, gateway);
        var services = new ServiceCollection().AddSingleton(gateway).AddSingleton(notifications).BuildServiceProvider();
        await commands.AddModuleAsync<NexusModule>(services);
        client.Ready += async () =>
        {
            await commands.RegisterCommandsToGuildAsync(gateway.Guild, deleteMissing: false);
            notifications.Start();
        };
        client.SlashCommandExecuted += async command =>
        {
            if (command.Data.Name != "nexus" || command.GuildId != gateway.Guild)
                return;

            var result = await commands.ExecuteCommandAsync(new SocketInteractionContext(client, command), services);
            if (result.IsSuccess)
                return;

            Console.Error.WriteLine($"Nexus interaction {command.Id} rejected by Discord handler: {result.Error}");
            var message = $"Команду выполнить не удалось. Если ошибка повторится, сообщи оператору номер {command.Id}.";
            if (command.HasResponded)
                await command.FollowupAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
            else
                await command.RespondAsync(message, ephemeral: true, allowedMentions: AllowedMentions.None);
        };
        client.SelectMenuExecuted += component => HandleComponentAsync(component, gateway);
        client.ButtonExecuted += component => HandleComponentAsync(component, gateway);
    }

    private static async Task HandleComponentAsync(SocketMessageComponent component, NexusGateway gateway)
    {
        if (component.GuildId != gateway.Guild || !component.Data.CustomId.StartsWith("nexus:", StringComparison.Ordinal))
            return;

        var id = component.Data.CustomId.Split(':');
        if (id.Length < 3 || !ulong.TryParse(id[2], NumberStyles.None, CultureInfo.InvariantCulture, out var owner) ||
            component.User.Id != owner)
        {
            await component.RespondAsync("Открой эту карточку своей командой.", ephemeral: true);
            return;
        }

        string path;
        string title;
        Guid? instance = null;
        int? round = null;
        var selected = component.Data.Values?.FirstOrDefault();
        switch (id[1])
        {
            case "ticket" when id.Length == 5 && int.TryParse(id[3], out var roundId) &&
                Guid.TryParseExact(id[4], "N", out var server) && int.TryParse(selected, out var ticket) && ticket > 0:
                path = $"tickets/history?ticket={ticket}";
                title = "Ахелп";
                instance = server;
                round = roundId;
                break;
            case "profile" when id.Length == 3 && Guid.TryParse(selected, out var target):
                path = $"staff/profile?player={target:D}";
                title = "Служебный профиль";
                break;
            case "notes" when id.Length == 4 && Guid.TryParseExact(id[3], "N", out var notes):
                path = $"staff/notes?player={notes:D}";
                title = "Служебные заметки";
                break;
            case "penalties" when id.Length == 4 && Guid.TryParseExact(id[3], "N", out var penalties):
                path = $"staff/penalties?player={penalties:D}";
                title = "Игровые наказания";
                break;
            default:
                await component.RespondAsync("Эта карточка устарела. Вызови команду заново.", ephemeral: true);
                return;
        }

        await component.DeferAsync(ephemeral: true);
        var route = path.Split('?', 2)[0];
        try
        {
            var (status, body) = await gateway.SendAsync(owner, path);
            if (status != HttpStatusCode.OK)
            {
                await component.FollowupAsync(NexusResponses.Describe(status, route, NexusResponses.StaffAccessFor(route)),
                    ephemeral: true, allowedMentions: AllowedMentions.None);
                return;
            }

            using var document = JsonDocument.Parse(body);
            var view = document.RootElement;
            var roundValue = NexusCards.Property(view, "round");
            if (instance != null && (!Guid.TryParse(NexusCards.Text(view, "instance"), out var current) ||
                current != instance || roundValue.ValueKind != JsonValueKind.Number || !roundValue.TryGetInt32(out var currentRound) || currentRound != round))
            {
                await component.FollowupAsync("Раунд сменился. Вызови /nexus tickets заново.", ephemeral: true);
                return;
            }

            await component.FollowupAsync(embed: NexusCards.Build(route, title, view, 1),
                components: NexusCards.BuildComponents(route, view, owner), ephemeral: true,
                allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            Console.Error.WriteLine($"Nexus interaction {component.Id} failed route={route}: {ex.GetType().Name}");
            await component.FollowupAsync("Карточку загрузить не удалось. Попробуй ещё раз.", ephemeral: true);
        }
    }
}
