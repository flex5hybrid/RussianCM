using System.Linq;
using Content.Server._RuMC14.Nexus;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Database;
using Robust.Shared.Network;

namespace Content.Server.CMU14.HelpRelay.AHelp;

public sealed partial class CMUTicketSystem
{
    internal NexusTicketJournal.Activity NexusActivity(CMUTicketInfo ticket) => _nexusJournal.GetActivity(ticket);

    internal bool NexusVersionMatches(CMUTicketInfo ticket, string? expected)
        => expected == null || expected == NexusActivity(ticket).Version;

    internal IEnumerable<CMUTicketInfo> NexusTickets => _tickets.Values;

    internal object GetNexusTicketCounts(NetUserId actor)
    {
        var open = 0;
        var mine = 0;
        var waiting = 0;
        var closed = 0;
        foreach (var ticket in _tickets.Values)
        {
            if (ticket.Status == CMUTicketStatus.Closed)
            {
                closed++;
                continue;
            }

            if (ticket.Status == CMUTicketStatus.Open)
                open++;
            if (ticket.ClaimedBy == actor)
                mine++;
            if (NexusActivity(ticket).WaitingSince != null)
                waiting++;
        }

        return new { active = _tickets.Count - closed, open, mine, waiting, closed };
    }

    internal (int Total, CMUTicketInfo[] Tickets)? GetNexusTicketPage(NetUserId actor, string? filter, int offset, int limit)
    {
        if (filter == null)
            return (TicketCount, GetTicketPage(offset, limit));
        if (filter is not ("active" or "waiting" or "open" or "mine" or "closed"))
            return null;

        var filtered = _tickets.Values.Where(ticket => filter switch
        {
            "open" => ticket.Status == CMUTicketStatus.Open,
            "mine" => ticket.Status == CMUTicketStatus.Claimed && ticket.ClaimedBy == actor,
            "waiting" => ticket.Status != CMUTicketStatus.Closed && NexusActivity(ticket).WaitingSince != null,
            "closed" => ticket.Status == CMUTicketStatus.Closed,
            _ => ticket.Status != CMUTicketStatus.Closed,
        }).ToArray();
        var ordered = filter == "closed"
            ? filtered.OrderByDescending(ticket => ticket.ClosedAt).ThenByDescending(ticket => ticket.Id)
            : filtered.OrderBy(ticket => NexusActivity(ticket).WaitingSince ?? DateTime.MaxValue)
                .ThenByDescending(ticket => NexusActivity(ticket).LastActivity).ThenBy(ticket => ticket.Id);
        return (filtered.Length, ordered.Skip(offset).Take(limit).ToArray());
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
        BroadcastUpdate(ticket, adminName, reason);
        return CMUTicketActionResult.Success;
    }

    public CMUTicketActionResult NexusAssign(NetUserId player, NetUserId staffId, string staffName,
        NetUserId assignee, string assigneeName)
    {
        var result = TryClaim(player, assignee, assigneeName, staffName);
        if (result == CMUTicketActionResult.Success)
        {
            var ticket = _tickets[player];
            _adminLog.Add(LogType.AdminMessage, LogImpact.Low,
                $"{staffName:admin} ({staffId}) assigned AHelp ticket #{ticket.Id} to {assigneeName:admin}");
        }

        return result;
    }
}
