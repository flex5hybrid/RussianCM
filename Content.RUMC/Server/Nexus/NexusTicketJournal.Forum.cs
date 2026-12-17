using Content.Server.CMU14.HelpRelay.AHelp;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Utility;

namespace Content.Server._RuMC14.Nexus;

public sealed partial class NexusTicketJournal
{
    // On the very first start GameTicker assigns a real round to existing lobby tickets. All subsequent
    // rounds run the ordinary cleanup first. Never infer continuity from a reused ticket number.
    internal void MoveForumLobbyTickets(int round)
    {
        if (round <= 0 || _api.ForumFeed is not {} feed)
            return;

        foreach (var ticket in EntityManager.System<CMUTicketSystem>().NexusTickets)
        {
            if (GetActivity(ticket).InForumLobby)
                RecordForumEvent(feed, ticket, round, DateTime.UtcNow, null, null, null);
        }
    }

    private void RecordForumMessage(NexusForumFeed feed, CMUTicketInfo ticket, int round,
        CMUTicketMessageEntry line, string? author, string? body)
    {
        var system = line.TrueSender == SharedBwoinkSystem.SystemUserId;
        if (system && line.AdminOnly)
            return; // CMU sends the formatted echo first. BroadcastUpdate supplies the resulting state once.

        var kind = system ? "system" : line.AdminOnly ? "comment" : line.TrueSender == ticket.Player ? "player" : "staff";
        // Keep player/staff input verbatim, including literal brackets. Never copy admin markup, links or sender IDs.
        body ??= line.PlayerVisibleText;
        if (body == null)
        {
            var plain = FormattedMessage.RemoveMarkupPermissive(line.Text).Trim();
            var prefix = system || author == null ? -1 : plain.IndexOf(author + ": ", StringComparison.Ordinal);
            body = prefix < 0 ? plain : plain[(prefix + author!.Length + 2)..];
        }

        RecordForumEvent(feed, ticket, round, line.SentAt, kind, author, body);
    }

    private void RecordForumEvent(NexusForumFeed feed, CMUTicketInfo ticket, int round, DateTime timestamp,
        string? kind, string? author, string? body)
    {
        if (kind == "acknowledge")
            body = Loc.GetString("cmu-ahelp-ticket-acknowledge-text");

        const int limit = CMUTicketSystem.MaxStoredTextLength;
        if (body is { Length: > limit })
            body = body[..(char.IsHighSurrogate(body[limit - 1]) ? limit - 1 : limit)];
        var state = GetActivity(ticket);
        // Also handle a message arriving after IncrementRoundNumber but before RoundStartingEvent.
        if (round > 0 && state.InForumLobby)
            Send("status", null, null, 0);
        state.InForumLobby = round == 0;
        if (kind != null)
            Send(kind, author, body, null);

        void Send(string type, string? sender, string? text, int? previousRound)
            => feed.Queue(new NexusForumEvent(Guid.NewGuid().ToString("N"), _api.NexusInstance, round, ticket.Id,
                ticket.Player.UserId, ticket.PlayerName, timestamp.ToUniversalTime(), type, sender, text,
                ticket.Status.ToString(), ticket.ClaimedByName,
                ticket.Status != CMUTicketStatus.Closed && state.WaitingSince != null,
                ticket.AcknowledgedBy != null, state.Version, previousRound, ticket.AnsweredBy != null));
    }
}
