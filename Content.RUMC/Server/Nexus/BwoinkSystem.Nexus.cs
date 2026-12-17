using System.Threading.Tasks;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Players.RateLimiting;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Administration.Systems;

public sealed partial class BwoinkSystem
{
    private readonly Dictionary<NetUserId, (TimeSpan Expires, int Count)> _nexusOfflineRateLimits = new();
    private int _nexusOfflineRateLimitRound = -1;

    internal async Task<bool> TrySendNexusReply(NetUserId staff, string staffName, AdminData adminData,
        ICommonSession? session, NetUserId player, int round, int ticketId, string text, bool staffOnly,
        Func<Task<bool>> remainsAuthorized, string? expectedVersion = null)
    {
        if (!adminData.HasFlag(AdminFlags.Adminhelp) || !CurrentTicket())
            return false;

        if (session != null && session.Channel.IsConnected)
        {
            if (_rateLimit.CountAction(session, RateLimitKey) != RateLimitStatus.Allowed)
                return false;
        }
        else if (!AllowOfflineNexusReply(staff, round))
        {
            return false;
        }

        var message = new BwoinkTextMessage(player, staff, text, sentAt: DateTime.UtcNow, playSound: !staffOnly,
            adminOnly: staffOnly);
        var adminLine = await FormatFullMessageForRecipient(true, adminData, staff, staffName, message);
        var playerLine = staffOnly ? null : await FormatFullMessageForRecipient(false, adminData, staff, staffName, message);
        if (!await remainsAuthorized() || !CurrentTicket())
            return false;

        _activeConversations[player] = DateTime.Now;
        _cmuTickets.RecordMessage(player, staff, staffName, adminLine.Text, staffOnly, adminLine.PlaySound,
            adminLine.SentAt, text);
        var admins = GetTargetAdmins();
        foreach (var channel in admins)
            RaiseNetworkEvent(adminLine, channel);

        if (playerLine != null && _playerManager.TryGetSessionById(player, out var recipient) &&
            !admins.Contains(recipient.Channel))
            RaiseNetworkEvent(playerLine, recipient.Channel);
        if (!staffOnly && _webhookUrl.Length > 0)
        {
            var relay = new AHelpMessageParams(staffName, text, true, _gameTicker.RoundDuration().ToString(@"hh\:mm\:ss"),
                _gameTicker.RunLevel, playedSound: true);
            _messageQueues.GetOrNew(player).Enqueue(GenerateAHelpMessage(relay));
        }

        return true;

        bool CurrentTicket() => _gameTicker.RoundId == round &&
            _cmuTickets.GetTicket(player) is { } ticket && ticket.Id == ticketId &&
            ticket.Status != CMUTicketStatus.Closed && _cmuTickets.NexusVersionMatches(ticket, expectedVersion);
    }

    private bool AllowOfflineNexusReply(NetUserId staff, int round)
    {
        if (_nexusOfflineRateLimitRound != round)
        {
            _nexusOfflineRateLimitRound = round;
            _nexusOfflineRateLimits.Clear();
        }

        var now = _timing.RealTime;
        var bucket = _nexusOfflineRateLimits.GetValueOrDefault(staff);
        if (bucket.Expires <= now)
            bucket = (now + TimeSpan.FromSeconds(_config.GetCVar(CCVars.AhelpRateLimitPeriod)), 0);

        if (bucket.Count >= _config.GetCVar(CCVars.AhelpRateLimitCount))
            return false;

        _nexusOfflineRateLimits[staff] = (bucket.Expires, bucket.Count + 1);
        return true;
    }
}
