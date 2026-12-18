using System.Threading.Tasks;
using Content.Shared.Players.RateLimiting;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server.Administration.Systems;

public sealed partial class BwoinkSystem
{
    // The Discord limit follows the account across reconnects. Online messages also share the game's AHelp budget.
    internal bool AllowNexusPlayerReply(NetUserId player, int round)
        => AllowOfflineNexusReply(player, round) &&
           (!_playerManager.TryGetSessionById(player, out var session) || !session.Channel.IsConnected ||
            _rateLimit.CountAction(session, RateLimitKey) == RateLimitStatus.Allowed);

    internal async Task<(BwoinkTextMessage Admin, BwoinkTextMessage Player)> FormatNexusPlayerReply(
        NetUserId player, string name, string text)
    {
        // Personal messages are always ordinary AHelp messages, even for linked staff accounts.
        var input = new BwoinkTextMessage(player, player, text);
        var displayName = FormattedMessage.EscapeText(name);
        return (await FormatFullMessageForRecipient(true, null, player, displayName, input),
            await FormatFullMessageForRecipient(false, null, player, displayName, input));
    }

    internal bool DeliverNexusPlayerReply(NetUserId player, string name, string text,
        (BwoinkTextMessage Admin, BwoinkTextMessage Player) lines)
    {
        _activeConversations[player] = DateTime.Now;
        _cmuTickets.RecordMessage(player, player, name, lines.Admin.Text, false, true, lines.Admin.SentAt, text);

        var admins = GetTargetAdmins();
        foreach (var channel in admins)
            RaiseNetworkEvent(lines.Admin, channel);
        if (_playerManager.TryGetSessionById(player, out var recipient) && recipient.Channel.IsConnected &&
            !admins.Contains(recipient.Channel))
            RaiseNetworkEvent(lines.Player, recipient.Channel);

        var available = GetNonAfkAdmins();
        if (recipient != null)
            available.Remove(recipient.Channel);
        if (_webhookUrl.Length > 0)
        {
            var relay = new AHelpMessageParams(name, text, false, _gameTicker.RoundDuration().ToString(@"hh\:mm\:ss"),
                _gameTicker.RunLevel, playedSound: true, noReceivers: available.Count == 0);
            _messageQueues.GetOrNew(player).Enqueue(GenerateAHelpMessage(relay));
        }

        return available.Count != 0;
    }
}
