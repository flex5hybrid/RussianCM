using Content.Client.CMU14.HelpRelay.AHelp;
using Content.Client.UserInterface.Systems.Bwoink;
using Content.Shared.Administration;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Robust.Client.Player;
using Robust.Shared.Network;
using Robust.Client.UserInterface.CustomControls;
using Robust.Client.UserInterface.Controls;

// ReSharper disable once CheckNamespace
namespace Content.Client.Administration.UI.Bwoink;

// CMU14 class: AHelp ticket status, acknowledge, claim and close controls for the admin AHelp window.
// Visibility here is only convenience; the server rechecks Adminhelp on every request.
public sealed partial class BwoinkControl
{
    [Dependency] private IEntitySystemManager _cmuEntitySystems = default!;
    [Dependency] private IPlayerManager _cmuPlayerManager = default!;

    private CMUTicketClientSystem? _cmuTickets;
    private CMUTicketCloseWindow? _cmuCloseWindow;

    private void CMUInitTickets()
    {
        if (!_cmuEntitySystems.TryGetEntitySystem(out _cmuTickets))
            return;

        _cmuTickets.OnTicketsChanged += CMUOnTicketsChanged;

        CMUTicketAcknowledge.OnPressed += _ =>
        {
            if (_currentPlayer != null)
                _cmuTickets?.Acknowledge(_currentPlayer.SessionId);
        };

        CMUTicketClaim.OnPressed += _ =>
        {
            if (_currentPlayer == null || _cmuTickets == null)
                return;

            var player = _currentPlayer.SessionId;
            var ticket = _cmuTickets.GetTicket(player);
            if (ticket?.ClaimedBy != null && ticket.ClaimedBy == _cmuPlayerManager.LocalUser)
                _cmuTickets.Unclaim(player);
            else
                _cmuTickets.Claim(player);
        };

        CMUTicketClose.OnPressed += _ => CMUOpenCloseWindow();
        CMUResponses.OnPressed += _ => CMUOpenStaffWindow(true);
        CMUTotals.OnPressed += _ => CMUOpenStaffWindow(false);
    }

    /// <summary>
    /// Idempotent. Also called by the AHelp handler on dispose, because a replaced handler closes
    /// its window without disposing this control, which would otherwise stay subscribed.
    /// </summary>
    internal void CMUShutdownTickets()
    {
        if (_cmuTickets != null)
            _cmuTickets.OnTicketsChanged -= CMUOnTicketsChanged;
        _cmuStaffWindow?.Close();
        _cmuTickets = null;

        _cmuCloseWindow?.Close();
        _cmuCloseWindow = null;
    }

    private void CMUOnTicketsChanged()
    {
        if (Disposed)
            return;

        ChannelSelector.PopulateList();
        CMUUpdateTicketControls();
    }

    private DefaultWindow? _cmuStaffWindow;

    private bool CMUHasActiveTicket(NetUserId player)
        => _cmuTickets?.GetTicket(player) is { Status: not CMUTicketStatus.Closed };

    private void CMUOpenStaffWindow(bool responses)
    {
        if (_cmuTickets == null)
            return;

        _cmuStaffWindow?.Close();
        var window = _cmuStaffWindow = new DefaultWindow
        {
            Title = Loc.GetString(responses ? "cmu-ahelp-responses" : "cmu-ahelp-scores"),
            MinSize = new System.Numerics.Vector2(360, 200),
        };
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        window.Contents.AddChild(new ScrollContainer { Children = { list }, HScrollEnabled = false });
        if (responses && _currentPlayer is { } selected)
        {
            foreach (var id in new[] { "handling", "ic", "mentor", "details", "unrelated", "thanks" })
            {
                var reply = Loc.GetString("cmu-ahelp-reply-" + id);
                var button = new Button { Text = Loc.GetString("cmu-ahelp-label-" + id), ToolTip = reply };
                button.OnPressed += _ =>
                {
                    window.Close();
                    if (_currentPlayer?.SessionId == selected.SessionId)
                        AHelpHelper.EnsurePanel(selected.SessionId).CMUInsertReply(reply);
                };
                list.AddChild(button);
            }
        }
        else
        {
            list.AddChild(new Label { Text = Loc.GetString("cmu-ahelp-score-heading") });
            foreach (var score in _cmuTickets.Scores)
                list.AddChild(new Label { Text = Loc.GetString("cmu-ahelp-score",
                    ("name", score.Name), ("claims", score.Claims), ("closed", score.Resolved)) });
        }

        window.OpenCentered();
    }

    private void CMUOpenCloseWindow()
    {
        if (_currentPlayer == null || _cmuTickets == null)
            return;

        var player = _currentPlayer.SessionId;
        _cmuCloseWindow?.Close();
        _cmuCloseWindow = new CMUTicketCloseWindow();
        _cmuCloseWindow.Title = $"{Loc.GetString("cmu-ahelp-ticket-close-window-title")}: {_currentPlayer.Username}";
        _cmuCloseWindow.OnConfirm += reason => _cmuTickets?.Close(player, reason);
        _cmuCloseWindow.OnClose += () => _cmuCloseWindow = null;
        _cmuCloseWindow.OpenCentered();
        _cmuCloseWindow.ReasonEdit.GrabKeyboardFocus();
    }

    /// <summary>
    /// Open tickets nobody has acknowledged, answered or claimed; these sort to the top.
    /// </summary>
    private bool CMUIsTicketWaiting(NetUserId player)
        => _cmuTickets?.GetTicket(player) is { Status: CMUTicketStatus.Open, AcknowledgedBy: null, AnsweredBy: null };

    private string CMUTicketGlyph(NetUserId player)
        => _cmuTickets?.GetTicket(player) switch
        {
            { Status: CMUTicketStatus.Open, AcknowledgedBy: null, AnsweredBy: null } => Loc.GetString("cmu-ahelp-ticket-glyph-open") + " ",
            { Status: CMUTicketStatus.Open, AnsweredBy: not null } => Loc.GetString("cmu-ahelp-ticket-glyph-answered") + " ",
            { Status: CMUTicketStatus.Open } => Loc.GetString("cmu-ahelp-ticket-glyph-acknowledged") + " ",
            { Status: CMUTicketStatus.Claimed } => Loc.GetString("cmu-ahelp-ticket-glyph-claimed") + " ",
            _ => string.Empty,
        };

    private void CMUUpdateTicketControls()
    {
        // Through the AHelp controller so in-game admins, who are inactive, keep the ticket controls.
        var visible = _cmuTickets != null && _ui.GetUIController<AHelpUIController>().CMUHasAhelp();
        CMUTicketRow.Visible = visible;
        CMUStaffRow.Visible = visible;
        if (!visible)
            _cmuStaffWindow?.Close();
        if (!visible)
            return;

        var ticket = _currentPlayer == null ? null : _cmuTickets!.GetTicket(_currentPlayer.SessionId);
        var active = ticket is { Status: not CMUTicketStatus.Closed };
        CMUTicketClaim.Disabled = !active;
        CMUResponses.Disabled = _currentPlayer == null;
        CMUViewers.Text = ticket == null ? "" : Loc.GetString("cmu-ahelp-seen",
            ("names", ticket.Viewers.Length == 0 ? "—" : string.Join(", ", ticket.Viewers)));
        CMUViewers.ToolTip = CMUViewers.Text;
        CMUTicketClose.Disabled = !active;
        CMUTicketAcknowledge.Disabled = ticket is not { Status: CMUTicketStatus.Open, AcknowledgedBy: null, AnsweredBy: null };

        var mine = ticket?.ClaimedBy != null && ticket.ClaimedBy == _cmuPlayerManager.LocalUser;
        CMUTicketClaim.Text = Loc.GetString(mine
            ? "cmu-ahelp-ticket-unclaim"
            : ticket?.ClaimedBy != null
                ? "cmu-ahelp-ticket-take-over"
                : "cmu-ahelp-ticket-claim");

        var status = ticket switch
        {
            null => Loc.GetString("cmu-ahelp-ticket-status-none"),
            { Status: CMUTicketStatus.Open, AcknowledgedBy: null, AnsweredBy: null } t => Loc.GetString("cmu-ahelp-ticket-status-open", ("id", t.Id)),
            { Status: CMUTicketStatus.Open, AnsweredBy: not null } t => Loc.GetString("cmu-ahelp-ticket-status-answered",
                ("id", t.Id),
                ("admin", t.AnsweredByName ?? string.Empty)),
            { Status: CMUTicketStatus.Open } t => Loc.GetString("cmu-ahelp-ticket-status-acknowledged",
                ("id", t.Id),
                ("admin", t.AcknowledgedByName ?? string.Empty)),
            { Status: CMUTicketStatus.Claimed } t => Loc.GetString("cmu-ahelp-ticket-status-claimed",
                ("id", t.Id),
                ("admin", t.ClaimedByName ?? string.Empty)),
            { } t => Loc.GetString("cmu-ahelp-ticket-status-closed",
                ("id", t.Id),
                ("admin", t.ClosedByName ?? string.Empty),
                ("reason", t.CloseReason ?? string.Empty)),
        };
        CMUTicketStatusLabel.Text = status;
        CMUTicketStatusLabel.ToolTip = status;
    }
}
public sealed partial class BwoinkPanel
{
    internal void CMUInsertReply(string text)
    {
        SenderLineEdit.Text = string.IsNullOrWhiteSpace(SenderLineEdit.Text) ? text : SenderLineEdit.Text + " " + text;
        SenderLineEdit.GrabKeyboardFocus();
    }
}
