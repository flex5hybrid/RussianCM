using Content.DiscordBot.Modules;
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

            await commands.ExecuteCommandAsync(new SocketInteractionContext(client, command), services);
        };
    }
}
