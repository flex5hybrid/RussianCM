using System.Linq;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Database;
using Robust.Shared.Network;

namespace Content.Server.CMU14.HelpRelay.AHelp;

public sealed partial class CMUTicketSystem
{
    internal (int Total, CMUTicketInfo[] Tickets)? GetNexusTicketPage(NetUserId actor, string? filter, int offset, int limit)
    {
        if (filter == null)
            return (TicketCount, GetTicketPage(offset, limit));

        Func<CMUTicketInfo, bool>? matches = filter switch
        {
            "active" => ticket => ticket.Status != CMUTicketStatus.Closed,
            "mine" => ticket => ticket.Status == CMUTicketStatus.Claimed && ticket.ClaimedBy == actor,
            "open" => ticket => ticket.Status == CMUTicketStatus.Open,
            "closed" => ticket => ticket.Status == CMUTicketStatus.Closed,
            _ => null,
        };
        if (matches == null)
            return null;

        var filtered = _tickets.Values.Where(matches).ToArray();
        return (filtered.Length, filtered.OrderByDescending(ticket => ticket.Id).Skip(offset).Take(limit).ToArray());
    }

    public CMUTicketActionResult NexusReopen(NetUserId player, NetUserId admin, string adminName, string reason)
    {
        if (!_tickets.TryGetValue(player, out var ticket) || ticket.Status != CMUTicketStatus.Closed)
            return CMUTicketActionResult.NoTicket;

        ticket = ticket with
        {
            Status = CMUTicketStatus.Open,
            ClosedAt = null,
            ClosedByName = null,
            CloseReason = null,
            ClaimedBy = null,
            ClaimedByName = null,
        };
        _tickets[player] = ticket;
        var notice = Loc.GetString("rumc-nexus-reopened", ("id", ticket.Id));
        AdminEcho(player, notice, adminName);
        SendToPlayer(player, notice);
        _adminLog.Add(LogType.AdminMessage, LogImpact.Low,
            $"{adminName:admin} reopened AHelp ticket #{ticket.Id} of {ticket.PlayerName:player}: {reason}");
        BroadcastUpdate(ticket);
        return CMUTicketActionResult.Success;
    }

    public CMUTicketActionResult NexusAssign(NetUserId player, NetUserId staffId, string staffName,
        NetUserId assignee, string assigneeName)
    {
        var result = TryClaim(player, assignee, assigneeName);
        if (result == CMUTicketActionResult.Success)
        {
            var ticket = _tickets[player];
            _adminLog.Add(LogType.AdminMessage, LogImpact.Low,
                $"{staffName:admin} ({staffId}) assigned AHelp ticket #{ticket.Id} to {assigneeName:admin}");
        }

        return result;
    }
}
