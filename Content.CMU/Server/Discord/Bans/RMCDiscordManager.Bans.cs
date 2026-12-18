using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuCM.Discord;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.Discord.Bans;
using Discord;
using Discord.WebSocket;

namespace Content.Server._RMC14.Discord;

public sealed partial class RMCDiscordManager
{
    [Dependency] private IBanManager _bans = default!;
    private BanPanel? _banPanel;

    private void InitializeBanPanel()
    {
        _banPanel = _config.GetCVar(CMUDiscordBanCVars.Enabled)
            ? new BanPanel(this, new CMUBanCards(_linkLoc), _linkLifetime.Token)
            : null;
    }

    // One instance per bot session. Old callbacks retain their cancelled token after Restart().
    private sealed class BanPanel(RMCDiscordManager manager, CMUBanCards cards, CancellationToken stop)
    {
        private readonly CMUDiscordBans _actions = new(manager._linkDb, manager._bans, cards, stop);
        private readonly SemaphoreSlim _requests = new(4, 4);
        private readonly CMUBanCard _panel = cards.Panel();
        private readonly CMUBanCard _error = cards.Notice("error");
        private readonly CMUBanCard _busy = cards.Notice("busy");
        private readonly Func<CMULiftTarget, Modal> _liftForm = cards.LiftForm();
        private readonly Dictionary<string, Modal> _forms =
            new[] { CMUBanCards.Issue, CMUBanCards.Ckey, CMUBanCards.Character }.ToDictionary(key => key, cards.Form);
        private int _publishing;

        internal void Connect(DiscordSocketClient client)
        {
            client.Ready += () =>
            {
                if (Interlocked.Exchange(ref _publishing, 1) == 0)
                    _ = Publish(client);
                return Task.CompletedTask;
            };
            client.ButtonExecuted += button => Handle(button, button.Data.CustomId);
            client.ModalSubmitted += modal => Handle(modal, modal.Data.CustomId);
        }

        private async Task Publish(DiscordSocketClient client)
        {
            try
            {
                while (!stop.IsCancellationRequested)
                {
                    try
                    {
                        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                        timeout.CancelAfter(TimeSpan.FromMinutes(2));
                        var options = new RequestOptions { CancelToken = timeout.Token, Timeout = 10000 };
                        if (await client.Rest.GetChannelAsync(CMUDiscordBans.Channel, options) is not ITextChannel channel
                            || !CMUDiscordBans.InChannel(channel.GuildId, channel.Id))
                            throw new InvalidOperationException();
                        var message = await DiscordLinkPanel.PublishPanel(channel, client.CurrentUser.Id,
                            CMUBanCards.Issue, null, _panel.Embed, _panel.Buttons!, options);
                        manager._sawmill.Info($"Discord ban panel ready: {message.Id}");
                        return;
                    }
                    catch (Exception e) when (!stop.IsCancellationRequested)
                    {
                        manager._sawmill.Warning($"Cannot publish Discord ban panel ({e.GetType().Name}). Check channel permissions.");
                        await Task.Delay(TimeSpan.FromMinutes(1), stop);
                    }
                }
            }
            catch (Exception) when (stop.IsCancellationRequested) { }
            finally { Interlocked.Exchange(ref _publishing, 0); }
        }

        private async Task Handle(SocketInteraction interaction, string action)
        {
            if (stop.IsCancellationRequested || !action.StartsWith(CMUBanCards.Prefix, StringComparison.Ordinal)
                || !CMUDiscordBans.InChannel(interaction.GuildId, interaction.ChannelId) || interaction.User.IsBot)
                return;
            try
            {
                if (interaction is SocketMessageComponent button)
                {
                    if (_forms.TryGetValue(action, out var form))
                    {
                        await button.RespondWithModalAsync(form);
                        return;
                    }
                    // Only mutate our private results. Never replace the shared panel with ban data.
                    if ((button.Message.Flags & MessageFlags.Ephemeral) != MessageFlags.Ephemeral)
                        return;
                    if (CMULiftTarget.TryParse(action, out var target))
                    {
                        await button.RespondWithModalAsync(_liftForm(target));
                        return;
                    }
                    await button.DeferAsync();
                }
                else if (interaction is SocketModal modal &&
                         (_forms.ContainsKey(action) || CMULiftTarget.TryParse(action, out _)))
                {
                    // A plain DeferAsync on a button-originated modal targets the public message.
                    await modal.DeferLoadingAsync(ephemeral: true);
                }
                else
                    return;

                // Release the gateway as soon as the interaction is acknowledged.
                if (!_requests.Wait(0))
                {
                    await interaction.FollowupAsync(embed: _busy.Embed, ephemeral: true, allowedMentions: AllowedMentions.None);
                    return;
                }
                manager._linkTasks.RunOnMainThread(() => _ = Respond(interaction, action));
            }
            catch (Exception e)
            {
                manager._sawmill.Warning($"Cannot acknowledge Discord ban request: {e.GetType().Name}");
            }
        }

        private async Task Respond(SocketInteraction interaction, string action)
        {
            try
            {
                var response = _error;
                try
                {
                    string Field(string name) => interaction is SocketModal modal
                        ? modal.Data.Components.FirstOrDefault(c => c.CustomId == name)?.Value ?? ""
                        : "";
                    var liftNickname = CMULiftTarget.TryParse(action, out _) ? Field("admin_nickname") : "";
                    response = await _actions.Execute(interaction.User.Id, action, Field("query"),
                        Field("duration"), Field("reason"), liftNickname);
                }
                catch (Exception e) when (!stop.IsCancellationRequested)
                {
                    manager._sawmill.Error($"Discord ban request failed ({interaction.Id}): {e.GetType().Name}");
                }
                if (stop.IsCancellationRequested)
                    return;
                await interaction.ModifyOriginalResponseAsync(p =>
                {
                    p.Embed = response.Embed;
                    p.Components = response.Buttons ?? new ComponentBuilder().Build();
                    p.AllowedMentions = AllowedMentions.None;
                });
            }
            catch (Exception e)
            {
                if (!stop.IsCancellationRequested)
                    manager._sawmill.Warning($"Cannot deliver Discord ban response ({interaction.Id}): {e.GetType().Name}");
            }
            finally { _requests.Release(); }
        }
    }
}
