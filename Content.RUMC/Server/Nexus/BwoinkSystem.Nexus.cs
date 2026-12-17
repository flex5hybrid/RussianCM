using System.Threading.Tasks;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Players.RateLimiting;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Administration.Systems;

public sealed partial class BwoinkSystem
{
    public async Task<bool> TrySendNexusReply(ICommonSession staff, NetUserId player, int round, int ticketId,
        string text, bool staffOnly)
    {
        var adminData = CMUAhelpAdminData(staff);
        if (adminData?.HasFlag(AdminFlags.Adminhelp) != true || !CurrentTicket() ||
            _rateLimit.CountAction(staff, RateLimitKey) != RateLimitStatus.Allowed)
            return false;

        var message = new BwoinkTextMessage(player, staff.UserId, text, sentAt: DateTime.UtcNow, playSound: !staffOnly,
            adminOnly: staffOnly);
        var adminLine = await FormatFullMessageForRecipient(true, adminData, staff, message);
        var playerLine = staffOnly ? null : await FormatFullMessageForRecipient(false, adminData, staff, message);
        if (CMUAhelpAdminData(staff)?.HasFlag(AdminFlags.Adminhelp) != true || !CurrentTicket())
            return false;

        _activeConversations[player] = DateTime.Now;
        _cmuTickets.OnMessageAccepted(player, staff, adminLine, text);
        var admins = GetTargetAdmins();
        foreach (var channel in admins)
            RaiseNetworkEvent(adminLine, channel);

        if (playerLine != null && _playerManager.TryGetSessionById(player, out var recipient) &&
            !admins.Contains(recipient.Channel))
            RaiseNetworkEvent(playerLine, recipient.Channel);
        if (!staffOnly && _webhookUrl.Length > 0)
        {
            var relay = new AHelpMessageParams(staff.Name, text, true, _gameTicker.RoundDuration().ToString(@"hh\:mm\:ss"),
                _gameTicker.RunLevel, playedSound: true);
            _messageQueues.GetOrNew(player).Enqueue(GenerateAHelpMessage(relay));
        }

        return true;

        bool CurrentTicket() => _gameTicker.RoundId == round &&
            _cmuTickets.GetTicket(player) is { } ticket && ticket.Id == ticketId &&
            ticket.Status != CMUTicketStatus.Closed;
    }
}
