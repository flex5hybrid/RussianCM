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
        var forum = NexusForum.Create(client, gateway);
        var services = new ServiceCollection().AddSingleton(gateway).AddSingleton(notifications).BuildServiceProvider();
        await commands.AddModuleAsync<NexusModule>(services);
        await commands.AddModuleAsync<NexusMemberModule>(services);
        client.Ready += async () =>
        {
            var registered = await commands.RegisterCommandsToGuildAsync(gateway.Guild, deleteMissing: false);
            notifications.Start(registered.FirstOrDefault(c => c.Name == "nexus")?.Id);
            forum?.Start();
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

        client.SelectMenuExecuted += component => HandleAsync(component, gateway, notifications, component.Data.CustomId,
            component.Data.Values?.FirstOrDefault());
        client.ButtonExecuted += component =>
        {
            if (!component.Data.CustomId.StartsWith("nxfm:", StringComparison.Ordinal))
                return HandleAsync(component, gateway, notifications, component.Data.CustomId);
            // Do not block the gateway receive loop on a game read or Discord REST.
            if (component.GuildId == gateway.Guild)
                _ = ForumAsync(component, gateway, notifications, forum);
            return Task.CompletedTask;
        };
        client.ModalSubmitted += modal => HandleAsync(modal, gateway, notifications, modal.Data.CustomId);
    }

    private static readonly NexusPanels Panels = new(TimeProvider.System);

    private static async Task ForumAsync(SocketMessageComponent component, NexusGateway gateway,
        NexusSubscriptions notifications, NexusForum? forum)
    {
        const string unavailable = "Этот тред не связан с действующим ахелпом Nexus. Открой /nexus panel.";
        try
        {
            var action = component.Data.CustomId.Split(':', 3)[1];
            async Task<NexusForumChoice> Read()
            {
                if (forum == null || await forum.ResolveAsync(component) is not { } binding)
                    return new(NexusWorkflow.Error(unavailable, NexusView.Home));
                return await new NexusForumActions(gateway.SendAsync).PrepareAsync(component.User.Id, binding, action);
            }

            var deadline = Task.Delay(1400);
            var loading = Read();
            if (NexusForumActions.IsForm(action) && await Task.WhenAny(loading, deadline) == loading &&
                (await loading).Action is { UsesForm: true } form)
            {
                await component.RespondWithModalAsync(Panels.ForumForm(component.User.Id, form));
                return;
            }

            // A normal component defer would edit the public post, leaking notes, logs or the confirmation.
            await component.DeferLoadingAsync(ephemeral: true);
            var choice = await loading;
            if (choice.Action is { UsesForm: false } step)
                await FinishAsync(component, gateway, notifications, step);
            else
            {
                var result = choice.Action == null ? choice.Screen : choice.Screen with
                {
                    Status = "Права проверены. Выбери действие в личной карточке ниже.",
                };
                await FinishAsync(component, gateway, notifications, new(NexusView.Home), prepared: result);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Nexus forum interaction {component.Id} unavailable ({ex.GetType().Name}).");
            try
            {
                const string error = "Не удалось сверить тред и игровые права. Проверь обращение в /nexus panel.";
                if (component.HasResponded)
                    await component.FollowupAsync(error, ephemeral: true, allowedMentions: AllowedMentions.None);
                else
                    await component.RespondAsync(error, ephemeral: true, allowedMentions: AllowedMentions.None);
            }
            catch (Exception failed) when (failed is HttpException or TimeoutException or InvalidOperationException or TaskCanceledException)
            {
                Console.Error.WriteLine($"Nexus forum interaction {component.Id} expired.");
            }
        }
    }

    internal static async Task OpenAsync(SocketInteraction interaction, NexusGateway gateway,
        NexusSubscriptions notifications, NexusView view, bool export = false)
    {
        await interaction.DeferAsync(ephemeral: true);
        _ = FinishAsync(interaction, gateway, notifications, new(view), export);
    }

    internal static async Task ReviewPenaltyAsync(SocketInteraction interaction, NexusGateway gateway,
        NexusSubscriptions notifications, string player, int id, string action, string reason, int? minutes)
    {
        await interaction.DeferAsync(ephemeral: true);
        var view = new NexusView("staff/penalties", "Наказания", "player=" + Uri.EscapeDataString(player));
        _ = FinishAsync(interaction, gateway, notifications,
            new(view, "review-" + action, reason, id, Minutes: action == "edit-ban" ? minutes : null));
    }

    private static async Task HandleAsync(SocketInteraction interaction, NexusGateway gateway,
        NexusSubscriptions notifications, string id, string? value = null)
    {
        if (interaction.GuildId != gateway.Guild ||
            !(id.StartsWith("nx:", StringComparison.Ordinal) || id.StartsWith("nxf:", StringComparison.Ordinal) ||
                id.StartsWith("nexus:", StringComparison.Ordinal)))
            return;

        try
        {
            if (id == "nx:reopen" && interaction is SocketMessageComponent)
            {
                await interaction.DeferAsync(ephemeral: true);
                _ = FinishAsync(interaction, gateway, notifications, new(NexusView.Home));
                return;
            }
            var step = Panels.Take(interaction.User.Id, id, value, interaction is SocketModal);
            if (step == null)
            {
                await interaction.RespondAsync("Эта панель уже обновлена или истекла. Повторно ничего не отправлено.",
                    ephemeral: true, allowedMentions: AllowedMentions.None,
                    components: new ComponentBuilder().WithButton("Открыть панель", "nx:reopen").Build());
                return;
            }

            if (step.UsesForm && interaction is SocketMessageComponent component)
            {
                var option = value == null ? id : $"{id}.{value}";
                await component.RespondWithModalAsync(NexusForms.Create(step, option));
                return;
            }

            // A direct forum modal needs its own private response. Never edit the public parent.
            if (interaction is SocketModal modal && id.EndsWith(":forum", StringComparison.Ordinal))
                await modal.DeferLoadingAsync(ephemeral: true);
            else
                await interaction.DeferAsync(ephemeral: true);
            _ = FinishAsync(interaction, gateway, notifications, step);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Nexus interaction {interaction.Id} rejected ({ex.GetType().Name})");
            if (interaction.HasResponded)
                return;
            try
            {
                await interaction.RespondAsync($"Не удалось открыть форму. Открой панель заново. Номер для поддержки — {interaction.Id}.",
                    ephemeral: true, allowedMentions: AllowedMentions.None,
                    components: new ComponentBuilder().WithButton("Открыть панель", "nx:reopen").Build());
            }
            catch (Exception responseError) when (responseError is HttpException or TimeoutException or InvalidOperationException or TaskCanceledException)
            {
                Console.Error.WriteLine($"Nexus interaction {interaction.Id} expired ({responseError.GetType().Name})");
            }
        }
    }

    private static async Task FinishAsync(SocketInteraction interaction, NexusGateway gateway,
        NexusSubscriptions notifications, NexusStep step, bool export = false, NexusResult? prepared = null)
    {
        try
        {
            var actor = interaction.User.Id;
            var avatar = interaction.User.GetAvatarUrl() ?? interaction.User.GetDefaultAvatarUrl();
            var workflow = new NexusWorkflow(gateway.SendAsync, notifications);
            NexusResult result;
            try
            {
                if (interaction is SocketModal form)
                {
                    string Field(string name) => form.Data.Components.FirstOrDefault(c => c.CustomId == name)?.Value ?? "";
                    step = NexusForms.Read(step, Field("text"), Field("character"), Field("round"), Field("duration"));
                }
                result = prepared ?? await workflow.Run(actor, step, avatar, export);
            }
            catch (NexusNotice notice)
            {
                result = NexusWorkflow.Error(notice.Message, notice.Recovery ?? step.View);
                if (interaction is SocketModal failed && step.UsesForm)
                {
                    var input = failed.Data.Components.FirstOrDefault(c => c.CustomId == "text")?.Value;
                    var retry = step.NeedsDuration && input is { Length: > 0 and <= 1000 } ? step with { Text = input } : step;
                    result.Panel.Button(1, "Исправить", retry, ButtonStyle.Primary);
                }
            }

            if (step.Action != "export")
            {
                var controls = result.Panel.Controls;
                Panels.Keep(actor, result.Panel);
                using var portrait = result.Panel.Portrait is { } bytes ? new MemoryStream(bytes, writable: false) : null;
                Task Show(Embed card, MemoryStream? image) => interaction.ModifyOriginalResponseAsync(message =>
                {
                    message.Content = result.Status ?? "";
                    message.Embed = card;
                    message.Components = controls;
                    message.Attachments = image == null ? Array.Empty<FileAttachment>() :
                        new[] { new FileAttachment(image, "nexus-portrait.png") };
                    message.AllowedMentions = AllowedMentions.None;
                });
                try
                {
                    await Show(result.Panel.Card, portrait);
                }
                catch (HttpException ex) when (portrait != null &&
                    ex.HttpCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.BadRequest)
                {
                    var fallback = result.Panel.Card.ToEmbedBuilder();
                    fallback.ThumbnailUrl = null;
                    await Show(fallback.WithFooter("Портрет недоступен в этом канале.").Build(), null);
                }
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
