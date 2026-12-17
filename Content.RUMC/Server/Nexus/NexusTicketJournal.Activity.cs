using System.Globalization;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Shared.Network;
using Robust.Shared.Utility;

namespace Content.Server._RuMC14.Nexus;

// Gameplay thread only. The bounded history can lose the last reply or the opening line.
// Keep only timings and a revision for the latest ticket of each channel, even with archiving off.
public sealed partial class NexusTicketJournal
{
    private readonly Dictionary<NetUserId, Activity> _activity = new();
    private ulong _revision;

    internal sealed class Activity(CMUTicketInfo ticket)
    {
        internal readonly int Id = ticket.Id;
        internal readonly DateTime OpenedAt = ticket.OpenedAt;
        internal string Version = "";
        internal DateTime LastActivity = ticket.OpenedAt.ToUniversalTime();
        internal DateTime? LastPlayerAt;
        internal DateTime? WaitingSince;
        internal DateTime? FirstReplyAt;
        internal bool InForumLobby;
    }

    internal Activity GetActivity(CMUTicketInfo ticket)
    {
        if (!_activity.TryGetValue(ticket.Player, out var state) || state.Id != ticket.Id || state.OpenedAt != ticket.OpenedAt)
            _activity[ticket.Player] = state = new Activity(ticket);

        return state;
    }

    private void Advance(Activity state)
        => state.Version = (++_revision).ToString("X", CultureInfo.InvariantCulture);

    private bool TrackMessage(CMUTicketInfo ticket, CMUTicketMessageEntry line)
    {
        if (line.AdminOnly || line.TrueSender == SharedBwoinkSystem.SystemUserId)
            return false;

        if (IsAcknowledgement(ticket.Player, line))
            return true;

        var state = GetActivity(ticket);
        Advance(state);
        state.LastActivity = line.SentAt.ToUniversalTime();
        if (line.TrueSender == ticket.Player)
        {
            state.LastPlayerAt = state.LastActivity;
            state.WaitingSince ??= state.LastActivity;
        }
        else
        {
            state.FirstReplyAt ??= state.LastActivity;
            state.WaitingSince = null;
        }

        return false;
    }

    // CMUTicketSystem.SendAcknowledgeLine stores the native acknowledgement without a player body.
    // Never pass that formatted line to the player: it contains the actual staff name.
    internal static bool IsAcknowledgement(NetUserId player, CMUTicketMessageEntry line)
        => !line.AdminOnly && !line.PlaySound && line.PlayerVisibleText == null &&
           line.TrueSender != player && line.TrueSender != SharedBwoinkSystem.SystemUserId &&
           line.Text.EndsWith("[/color]: " + FormattedMessage.EscapeText(
                   Robust.Shared.Localization.Loc.GetString("cmu-ahelp-ticket-acknowledge-text")),
               StringComparison.Ordinal);
}
