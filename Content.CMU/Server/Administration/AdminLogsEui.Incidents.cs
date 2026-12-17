using System.Linq;
using Content.Shared.Database;
using Robust.Shared.Network;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;
using System.Threading.Tasks;
using Content.Shared.Administration.Logs;
using Robust.Shared.Player;
using Content.Shared.Administration;
using Content.Shared.Follower;
using Content.Shared.Ghost.Components;
using Content.Shared.Popups;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogsEui
{
    private DateTime? _cmuRoundStart;
    private int _cmuLoad;
    private int? _cmuLoadedRound;
    private DateTime _cmuRefreshPlayers;
    private LogFilter? _cmuSending;

    private readonly Dictionary<int, SharedAdminLog> _cmuSent = new();
    private int _replayVersion;

    private async Task CMUSendScene(CMUSceneRequest request)
    {
        var filter = _filter;
        if (_adminLogs is not AdminLogManager manager || request.Round != filter.Round ||
            !_cmuSent.ContainsKey(request.Id))
            return;

        try
        {
            var scene = await manager.CMUGetScene(request.Round, request.Id, filter.CancellationToken);
            if (filter == _filter && !filter.CancellationToken.IsCancellationRequested &&
                _adminManager.HasAdminFlag(Player, AdminFlags.Logs))
                SendMessage(new CMUSceneReply(request.Round, request.Id, scene));
        }
        catch (OperationCanceledException) when (filter.CancellationToken.IsCancellationRequested)
        {
            // A newer search replaced this page.
        }
    }

    private async Task CMUSendReplay(CMUReplayRequest request)
    {
        var filter = _filter;
        if (request.Round != filter.Round || !_cmuSent.TryGetValue(request.Id, out var anchor) ||
            anchor.Points is not { Length: > 0 })
            return;

        // The server derives the location, range and participants from an event already sent to this viewer.
        // Snapshot on the game thread before querying the log store.
        var version = ++_replayVersion;
        var motion = _e.System<CMUIncidentSceneSystem>().ReadMotion(request.Round, anchor, out var limited);
        const int sampleLimit = 512;
        LogFilter Nearby(DateOrder order) => new()
        {
            Round = request.Round,
            Before = order == DateOrder.Ascending ? anchor.Date.AddMilliseconds(RadiusMs).AddTicks(1) : anchor.Date,
            After = order == DateOrder.Ascending ? anchor.Date.AddTicks(-1) : anchor.Date.AddMilliseconds(-RadiusMs).AddTicks(-1),
            IncludePlayers = true,
            IncludeNonPlayers = true,
            DateOrder = order,
            Limit = sampleLimit,
            CancellationToken = filter.CancellationToken,
        };
        try
        {
            var left = await Task.Run(() => _adminLogs.All(Nearby(DateOrder.Descending)), filter.CancellationToken);
            if (version != _replayVersion || filter != _filter)
                return;
            var right = await Task.Run(() => _adminLogs.All(Nearby(DateOrder.Ascending)), filter.CancellationToken);
            if (version != _replayVersion || filter != _filter || filter.CancellationToken.IsCancellationRequested ||
                !_adminManager.HasAdminFlag(Player, AdminFlags.Logs))
                return;
            var replay = BuildReplay(anchor, left.Concat(right), motion,
                limited || left.Count >= sampleLimit || right.Count >= sampleLimit);
            SendMessage(new CMUReplayReply(request.Round, request.Id, replay));
        }
        catch (OperationCanceledException) when (filter.CancellationToken.IsCancellationRequested)
        {
            // A search or window close cancelled the clip.
        }
    }

    internal static CMUIncidentReplay BuildReplay(SharedAdminLog anchor, IEnumerable<SharedAdminLog> logs,
        CMUReplayTrack[] tracks, bool limited)
    {
        var origin = anchor.Points![0];
        const int radius = CMUIncidentScene.Radius;
        var cues = new List<CMUReplayCue>();
        var ids = new HashSet<int>();
        foreach (var log in logs.Prepend(anchor))
        {
            var offset = (log.Date - anchor.Date).TotalMilliseconds;
            if (Math.Abs(offset) > RadiusMs || !ids.Add(log.Id))
                continue;
            var cells = new List<byte>();
            if (log.Points is { Length: > 0 } points)
            {
                foreach (var point in points)
                {
                    var x = point.X - origin.X + radius;
                    var y = point.Y - origin.Y + radius;
                    if (point.Map != origin.Map || x < 0 || y < 0 || x >= CMUIncidentScene.Width || y >= CMUIncidentScene.Width)
                        continue;
                    var cell = (byte) (x + y * CMUIncidentScene.Width);
                    if (!cells.Contains(cell))
                        cells.Add(cell);
                }
                if (cells.Count == 0)
                    continue;
            }
            else if (!log.Players.Any(player => anchor.Players.Contains(player)))
                continue;

            var text = log.Message;
            var audience = text.LastIndexOf(" | Heard by: ", StringComparison.Ordinal);
            if (audience >= 0)
                text = text[..audience];
            if (text.Length > 480)
                text = text[..(char.IsHighSurrogate(text[479]) ? 479 : 480)] + "…";
            cues.Add(new CMUReplayCue(log.Id, (short) Math.Round(offset), log.Type, log.Impact, text, cells.ToArray()));
        }
        var chosen = cues.OrderBy(c => c.Id != anchor.Id).ThenBy(c => Math.Abs((int) c.Millis)).Take(MaxCues)
            .OrderBy(c => c.Millis).ThenBy(c => c.Id).ToArray();
        return new CMUIncidentReplay(tracks, chosen, limited || cues.Count > MaxCues);
    }

    private void CMUFollowFight(CMUFollowFightRequest request)
    {
        if (Player.AttachedEntity is not { } observer)
            return;

        EntityUid? target = null;
        if (_adminManager.HasAdminFlag(Player, AdminFlags.Admin) && _e.HasComponent<GhostComponent>(observer) &&
            _filter.Round == CurrentRoundId)
        {
            if (request.Participant is { } participant)
            {
                if (request.Round == CurrentRoundId && request.LogId is { } id &&
                    _cmuSent.TryGetValue(id, out var log) && log.Players.Contains(participant) &&
                    IoCManager.Resolve<ISharedPlayerManager>().TryGetSessionById(new NetUserId(participant), out var session))
                    target = session.AttachedEntity;
            }
            else if (_adminLogs is AdminLogManager manager)
                target = manager.CMULastCombatant;
        }

        if (target is { } live && live != observer && _e.EntityExists(live) &&
            _e.HasComponent<ActorComponent>(live) && !_e.HasComponent<GhostComponent>(live))
        {
            _e.System<FollowerSystem>().StartFollowingEntity(observer, live);
            return;
        }

        _e.System<SharedPopupSystem>().PopupEntity(
            Loc.GetString(request.Participant != null ? "cmu-logs-no-target" : "cmu-no-fight"), observer, observer);
    }
}
