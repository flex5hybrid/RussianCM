using System.Linq;
using Content.Server.Administration.Notes;
using Content.Shared.Administration.Notes;
using Content.Shared.CMU14.HelpRelay.AHelp;
using Content.Shared.Database;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.CMU14.HelpRelay.AHelp;

public sealed partial class CMUTicketSystem
{
    [Dependency] private IAdminNotesManager _notes = default!;
    private readonly Dictionary<NetUserId, CMUTicketScore> _scores = new();
    private readonly HashSet<(int Ticket, NetUserId Admin)> _countedClaims = new();
    private readonly Dictionary<NetUserId, DateTimeOffset> _watched = new();
    private readonly Dictionary<NetUserId, int> _queries = new();
    private int _queryId;
    private float _checkExpiry;

    private void InitializeStaffTools()
    {
        SubscribeNetworkEvent<CMUTicketViewedEvent>(OnViewed);
        _notes.NoteAdded += OnNote;
        _notes.NoteModified += OnNote;
        _notes.NoteDeleted += OnNote;
    }

    private void ShutdownStaffTools()
    {
        _queries.Clear();
        _notes.NoteAdded -= OnNote;
        _notes.NoteModified -= OnNote;
        _notes.NoteDeleted -= OnNote;
    }

    private void OnNote(SharedAdminNote note)
    {
        if (note.NoteType != NoteType.Watchlist)
            return;
        foreach (var player in note.Players)
            RefreshWatchlist(player);
    }

    private async void RefreshWatchlist(NetUserId player)
    {
        var query = _queries[player] = ++_queryId;
        try
        {
            var records = await _notes.GetActiveWatchlists(player.UserId);
            if (_queries.GetValueOrDefault(player) != query)
                return;

            var expiry = records.Select(r => r.ExpirationTime ?? DateTimeOffset.MaxValue).DefaultIfEmpty().Max();
            var changed = _watched.Remove(player);
            if (expiry > DateTimeOffset.UtcNow)
            {
                _watched[player] = expiry;
                changed = true;
            }

            if (changed)
                BroadcastStaff();
        }
        catch (Exception ex)
        {
            Log.Error($"Could not refresh AHelp watchlist for {player}: {ex}");
        }
        finally
        {
            if (_queries.GetValueOrDefault(player) == query)
                _queries.Remove(player);
        }
    }

    public override void Update(float frameTime)
    {
        _checkExpiry += frameTime;
        if (_checkExpiry < 10)
            return;
        _checkExpiry = 0;
        var now = DateTimeOffset.UtcNow;
        var changed = false;
        foreach (var (player, expiry) in _watched)
        {
            if (expiry <= now)
                changed |= _watched.Remove(player);
        }
        if (changed)
            BroadcastStaff();
    }

    private void OnViewed(CMUTicketViewedEvent ev, EntitySessionEventArgs args)
    {
        var admin = args.SenderSession;
        if (!IsTicketAdmin(admin) || !_tickets.TryGetValue(ev.Player, out var ticket) ||
            ev.Ticket != ticket.Id || ticket.Viewers.Contains(admin.Name))
            return;

        ticket = ticket with { Viewers = [.. ticket.Viewers, admin.Name] };
        _tickets[ev.Player] = ticket;
        BroadcastUpdate(ticket);
    }

    private void CountClaim(CMUTicketInfo ticket, NetUserId admin, string name)
    {
        if (!_countedClaims.Add((ticket.Id, admin)))
            return;
        var score = _scores.GetValueOrDefault(admin) ?? new CMUTicketScore(name, 0, 0);
        _scores[admin] = score with { Claims = score.Claims + 1 };
        BroadcastStaff();
    }

    private void CountResolution(NetUserId admin, string name)
    {
        var score = _scores.GetValueOrDefault(admin) ?? new CMUTicketScore(name, 0, 0);
        _scores[admin] = score with { Resolved = score.Resolved + 1 };
        BroadcastStaff();
    }

    public CMUTicketStaffEvent StaffData()
        => new(_scores.Values.OrderByDescending(s => s.Resolved).ThenByDescending(s => s.Claims)
            .ThenBy(s => s.Name).ToArray(), _watched.Keys.ToArray());

    private void BroadcastStaff()
    {
        var update = StaffData();
        foreach (var admin in GetTicketAdmins())
            RaiseNetworkEvent(update, admin.Channel);
    }
}
