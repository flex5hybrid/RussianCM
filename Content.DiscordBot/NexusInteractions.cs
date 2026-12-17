using System.Text;
using Discord.Net;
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
        await commands.AddModuleAsync<NexusMemberModule>(services);
        client.Ready += async () =>
        {
            await commands.RegisterCommandsToGuildAsync(gateway.Guild, deleteMissing: false);
            notifications.Start();
        };
        client.SlashCommandExecuted += command => Execute(command, command.Data.Name == "nexus");
        client.UserCommandExecuted += command => Execute(command, command.Data.Name == NexusMemberModule.Name);

        async Task Execute(SocketInteraction command, bool matches)
        {
            if (!matches || command.GuildId != gateway.Guild)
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
        }

        client.SelectMenuExecuted += component => HandleAsync(component, gateway, component.Data.CustomId,
            component.Data.Values?.FirstOrDefault());
        client.ButtonExecuted += component => HandleAsync(component, gateway, component.Data.CustomId);
        client.ModalSubmitted += modal => HandleAsync(modal, gateway, modal.Data.CustomId);
    }

    private static readonly NexusPanels Panels = new(TimeProvider.System);

    internal static async Task OpenAsync(SocketInteraction interaction, NexusGateway gateway, NexusView view, bool export = false)
    {
        await interaction.DeferAsync(ephemeral: true);
        _ = FinishAsync(interaction, gateway, new(view), export);
    }

    private static async Task HandleAsync(SocketInteraction interaction, NexusGateway gateway, string id, string? value = null)
    {
        if (interaction.GuildId != gateway.Guild ||
            !(id.StartsWith("nx:", StringComparison.Ordinal) || id.StartsWith("nxf:", StringComparison.Ordinal) ||
                id.StartsWith("nexus:", StringComparison.Ordinal)))
            return;

        try
        {
            var step = Panels.Take(interaction.User.Id, id, value, interaction is SocketModal);
            if (step == null)
            {
                await interaction.RespondAsync("Эта панель уже обновлена или истекла. Открой /nexus panel.",
                    ephemeral: true, allowedMentions: AllowedMentions.None);
                return;
            }

            if (step.UsesForm && interaction is SocketMessageComponent component)
            {
                var option = value == null ? id : $"{id}.{value}";
                await component.RespondWithModalAsync(NexusForms.Create(step, option));
                return;
            }

            // Components and their modals defer an update of the original ephemeral message.
            await interaction.DeferAsync(ephemeral: true);
            _ = FinishAsync(interaction, gateway, step);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Nexus interaction {interaction.Id} rejected ({ex.GetType().Name})");
        }
    }

    private static async Task FinishAsync(SocketInteraction interaction, NexusGateway gateway, NexusStep step, bool export = false)
    {
        try
        {
            var actor = interaction.User.Id;
            var avatar = interaction.User.GetAvatarUrl() ?? interaction.User.GetDefaultAvatarUrl();
            var workflow = new NexusWorkflow(gateway.SendAsync);
            NexusResult result;
            try
            {
                if (interaction is SocketModal form)
                {
                    string Field(string name) => form.Data.Components.FirstOrDefault(c => c.CustomId == name)?.Value ?? "";
                    step = NexusForms.Read(step, Field("text"), Field("character"), Field("round"));
                }
                result = await workflow.Run(actor, step, avatar, export);
            }
            catch (NexusNotice notice)
            {
                result = NexusWorkflow.Error(notice.Message, notice.Recovery ?? step.View);
            }

            if (step.Action != "export")
            {
                var controls = result.Panel.Controls;
                Panels.Keep(actor, result.Panel);
                await interaction.ModifyOriginalResponseAsync(message =>
                {
                    message.Content = result.Status ?? "";
                    message.Embed = result.Panel.Card;
                    message.Components = controls;
                    message.AllowedMentions = AllowedMentions.None;
                });
            }

            if (result.File != null)
            {
                await using var file = new MemoryStream(Encoding.UTF8.GetBytes(result.File));
                await interaction.FollowupWithFileAsync(file, result.FileName!, ephemeral: true, allowedMentions: AllowedMentions.None);
            }
            else if (step.Action == "export")
                await interaction.FollowupAsync(result.Status ?? result.Panel.Card.Description, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Nexus interaction {interaction.Id} failed ({ex.GetType().Name})");
            try
            {
                var text = step.Writes
                    ? "Не удалось показать результат. Перед повтором проверь запись в /nexus panel."
                    : "Не удалось показать карточку. Открой /nexus panel заново.";
                await interaction.FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);
            }
            catch (HttpException) { }
        }
    }

}
