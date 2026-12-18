using System.Linq;
using System.Threading;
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

    private CancellationTokenSource? _replayLoading;
    private (int Round, int Id)? _replayAnchor;
    private readonly HashSet<int> _replayTracks = new();

    private async Task CMUSendReplay(CMUReplayRequest request)
    {
        var filter = _filter;
        if (_adminLogs is not AdminLogManager manager || request.Round != filter.Round ||
            !_cmuSent.TryGetValue(request.Id, out var anchor) || anchor.Points is not { Length: > 0 })
            return;

        // Only navigate from a log already issued to this admin. A follow request must be for a
        // character previously observed in this replay. Never accept arbitrary coordinates or entity IDs.
        if (_replayAnchor != (request.Round, request.Id))
        {
            _replayAnchor = (request.Round, request.Id);
            _replayTracks.Clear();
        }
        var follow = _replayTracks.Contains(request.Follow) ? request.Follow : 0;
        _replayLoading?.Cancel();
        using var load = CancellationTokenSource.CreateLinkedTokenSource(filter.CancellationToken);
        _replayLoading = load;
        var token = load.Token;
        var version = ++_replayVersion;
        bool Valid() => !token.IsCancellationRequested && version == _replayVersion &&
            filter == _filter && _adminManager.HasAdminFlag(Player, AdminFlags.Logs);
        try
        {
            var live = request.Round == CurrentRoundId;
            var page = await manager.CMUReplayLogs(request.Round, anchor.Date, request.Offset, live, token);
            if (!Valid())
                return;
            var recorder = _e.System<CMUIncidentSceneSystem>();
            var frames = await recorder.ReplayFrames(request.Round, page.At, token);
            if (!Valid())
                return;

            var origin = ReplayOrigin(anchor.Points[0], frames, page.At, follow);
            var tracks = CMUIncidentSceneSystem.BuildTracks(frames,
                anchor with { Date = page.At, Points = [origin] }, out var limited, follow, MapRadius);
            var (scene, sceneAt) = await LoadScenery(manager, request.Round, anchor, origin, page, token);
            if (!Valid())
                return;
            var window = new CMUReplayWindow(page.Center, page.First, page.Last, origin, scene, sceneAt, live);
            var flights = CMUIncidentSceneSystem.BuildFlights(frames, origin, page.At, out var clipped);
            var replay = BuildReplay(anchor, page.Logs, tracks, limited || page.Limited || clipped, window)
                with { Flights = flights };
            _replayTracks.Clear();
            foreach (var track in tracks)
                _replayTracks.Add(track.Key);
            if (follow != 0)
                _replayTracks.Add(follow);
            SendMessage(new CMUReplayReply(request.Round, request.Id, replay, request.Serial));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // A newer request owns the viewer now.
        }
        catch (Exception ex)
        {
            _sawmill.Error($"Replay load failed for round {request.Round} log {request.Id}: {ex}");
            if (Valid())
                SendMessage(new CMUReplayReply(request.Round, request.Id, new([], [], true, Failed: true), request.Serial));
        }
        finally
        {
            if (_replayLoading == load)
                _replayLoading = null;
        }
    }

    internal static CMULogPoint ReplayOrigin(CMULogPoint origin, CMUIncidentSceneSystem.MotionFrame[] frames,
        DateTime at, int follow)
    {
        if (follow == 0)
            return origin;
        foreach (var frame in frames.OrderBy(f => Math.Abs((f.At - at).TotalMilliseconds)))
        {
            if (Math.Abs((frame.At - at).TotalMilliseconds) > 2 * SampleMs)
                break;
            foreach (var p in frame.People)
            {
                if (p.Key == follow)
                    return new(p.Map, (int) Math.Floor(p.Position.X), (int) Math.Floor(p.Position.Y), p.Name, null, p.Key);
            }
        }
        return origin;
    }

    internal static CMUIncidentReplay BuildReplay(SharedAdminLog anchor, IEnumerable<SharedAdminLog> logs,
        CMUReplayTrack[] tracks, bool limited, CMUReplayWindow? window = null)
    {
        var origin = window?.Origin ?? anchor.Points![0];
        var radius = window == null ? CMUIncidentScene.Radius : MapRadius;
        var width = radius * 2 + 1;
        var center = anchor.Date.AddMilliseconds(window?.Center ?? 0);
        var cues = new List<CMUReplayCue>();
        var ids = new HashSet<int>();
        foreach (var log in logs.Prepend(anchor))
        {
            var offset = (log.Date - center).TotalMilliseconds;
            if (Math.Abs(offset) > RadiusMs || !ids.Add(log.Id))
                continue;
            var cells = new List<byte>();
            byte? source = null;
            byte? target = null;
            CMURecordedSpeech? speech = null;
            string? tool = null;
            float? damage = null;
            var actor = 0;
            if (log.Points is { Length: > 0 } points)
            {
                foreach (var point in points)
                {
                    var x = point.X - origin.X + radius;
                    var y = point.Y - origin.Y + radius;
                    if (point.Role == CMUPointRole.Tool)
                        tool = point.Name;
                    if (point.Map != origin.Map || x < 0 || y < 0 || x >= width || y >= width)
                        continue;
                    var cell = (byte) (x + y * width);
                    if (point.Role == CMUPointRole.Actor)
                    {
                        source = cell;
                        actor = point.Track;
                        speech = point.Speech;
                    }
                    if (point.Role is CMUPointRole.Aim or CMUPointRole.Target)
                    {
                        target = cell;
                        damage = point.Damage;
                    }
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
            // Explicit allowlist. Private/admin/OOC chat must never be attributed to an in-world actor.
            var kind = CMUChatKind.None;
            if (log.Type == LogType.Chat && cells.Count > 0)
            {
                if (text.StartsWith("Say from ", StringComparison.Ordinal))
                    kind = CMUChatKind.Say;
                else if (text.StartsWith("Whisper from ", StringComparison.Ordinal))
                    kind = CMUChatKind.Whisper;
                else if (text.StartsWith("Emote from ", StringComparison.Ordinal))
                    kind = CMUChatKind.Emote;
                else if (text.StartsWith("Radio emote from ", StringComparison.Ordinal))
                    kind = CMUChatKind.RadioEmote;
                else if (text.StartsWith("Subtle emote from ", StringComparison.Ordinal))
                    kind = CMUChatKind.SubtleEmote;
            }
            if (kind != CMUChatKind.None)
            {
                source ??= cells[0];
                var split = text.IndexOf(": ", StringComparison.Ordinal);
                if (speech == null && split > 0)
                {
                    var body = text[(split + 2)..];
                    speech = new((kind is CMUChatKind.Say or CMUChatKind.Whisper) && body.EndsWith('.') ? body[..^1] : body);
                }
            }
            else
                speech = null;
            cues.Add(new CMUReplayCue(log.Id, (short) Math.Round(offset), log.Type, log.Impact, text, cells.ToArray(),
                actor, source, target, speech, tool, damage, kind));
        }
        var chosen = cues.OrderBy(c => c.Id != anchor.Id).ThenBy(c => Math.Abs((int) c.Millis)).Take(MaxCues)
            .OrderBy(c => c.Millis).ThenBy(c => c.Id).ToArray();
        return new CMUIncidentReplay(tracks, chosen, limited || cues.Count > MaxCues, window);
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
