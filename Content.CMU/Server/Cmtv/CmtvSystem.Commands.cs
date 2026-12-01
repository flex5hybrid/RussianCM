using System.Globalization;
using System.Linq;
using System.Net;
using Robust.Shared.Random;
using System.Text.Json.Serialization;
using Content.Shared._RMC14.TacticalMap;
using Content.Shared.CMU14.Cmtv;

namespace Content.Server.CMU14.Cmtv;

public sealed record CmtvCommand(
    [property: JsonPropertyName("command")] string? Command,
    [property: JsonPropertyName("args")] string? Args,
    [property: JsonPropertyName("user_id")] string? UserId,
    [property: JsonPropertyName("username")] string? Username,
    [property: JsonPropertyName("is_moderator")] bool Moderator);

public sealed partial class CmtvSystem
{
    private TimeSpan _nextFollow, _nextList, _nextFix;
    private readonly Dictionary<string, TimeSpan> _viewerFollow = new();
    private readonly Dictionary<string, TimeSpan> _viewerFix = new();

    public (HttpStatusCode, object) ActiveMobs()
    {
        var mobs = (_camera == null ? new List<Subject>() : Candidates(true)).Select(subject =>
        {
            TryComp<TacticalMapIconComponent>(subject.Body, out var icon);
            return new { name = Name(subject.Body), job = icon?.Icon?.RsiState, background = icon?.Background?.RsiState };
        }).ToArray();
        return (HttpStatusCode.OK, new { data = mobs, online = _camera != null });
    }

    public (HttpStatusCode, string) Command(CmtvCommand request)
    {
        var now = _time.CurTime;
        if (!ulong.TryParse(request.UserId, out var twitchId) || twitchId == 0 || twitchId.ToString(CultureInfo.InvariantCulture) != request.UserId)
            return (HttpStatusCode.BadRequest, Loc.GetString("cmu-cmtv-id-required"));
        if (request.Command == "link")
            return FinishLink(twitchId, request.Username, request.Args);
        if (_camera == null)
            return (HttpStatusCode.ServiceUnavailable, Loc.GetString("cmu-cmtv-offline"));
        switch (request.Command)
        {
            case "ping":
                return (HttpStatusCode.OK, Loc.GetString("cmu-cmtv-pong"));
            case "help":
                return (HttpStatusCode.OK, "!getmobs, !follow <character name>, !fixchat, !ping, !link <code>" +
                    (request.Moderator ? ", !changeperspective" : ""));
            case "getmobs":
                if (!request.Moderator && now < _nextList)
                    return (HttpStatusCode.TooManyRequests, Loc.GetString("cmu-cmtv-list-wait"));
                var names = Candidates(true).Select(s => Name(s.Body)).ToList();
                if (names.Count == 0)
                    return (HttpStatusCode.NotFound, Loc.GetString("cmu-cmtv-no-players"));
                if (!request.Moderator)
                    _nextList = now + TimeSpan.FromSeconds(30);
                return (HttpStatusCode.OK, string.Join(", ", names));
            case "fixchat":
                if (!request.Moderator && (now < _nextFix || now < _viewerFix.GetValueOrDefault(request.UserId!)))
                    return (HttpStatusCode.TooManyRequests, Loc.GetString("cmu-cmtv-caption-wait"));
                RaiseNetworkEvent(new CmtvClearCaptionsEvent(), _camera.Value.Session);
                if (!request.Moderator)
                {
                    _nextFix = now + TimeSpan.FromMinutes(3);
                    _viewerFix[request.UserId!] = now + TimeSpan.FromMinutes(9);
                }
                return (HttpStatusCode.OK, Loc.GetString("cmu-cmtv-caption-reset"));
            case "changeperspective":
                if (!request.Moderator)
                    return (HttpStatusCode.Forbidden, Loc.GetString("cmu-cmtv-moderator-only"));
                if (_highlightUntil > now)
                    return (HttpStatusCode.Conflict, Loc.GetString("cmu-cmtv-event-live"));
                var alternatives = Candidates(true, _live ?? _pending);
                if (alternatives.Count == 0)
                    return (HttpStatusCode.NotFound, Loc.GetString("cmu-cmtv-no-alternative"));
                Offer(_random.Pick(alternatives), ActivityWindow);
                return (HttpStatusCode.OK, Loc.GetString("cmu-cmtv-switch-requested"));
            case "follow":
                if (!request.Moderator && (now < _nextFollow || now < _viewerFollow.GetValueOrDefault(request.UserId!)))
                    return (HttpStatusCode.TooManyRequests, Loc.GetString("cmu-cmtv-follow-wait"));
                if (_highlightUntil > now)
                    return (HttpStatusCode.Conflict, Loc.GetString("cmu-cmtv-event-live"));
                var matches = Candidates(false).Where(s => Name(s.Body).Equals(request.Args, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (matches.Length != 1)
                    return (HttpStatusCode.NotFound, Loc.GetString("cmu-cmtv-name-required"));
                if (matches[0] == _pending || matches[0] == _live)
                    return (HttpStatusCode.Conflict, Loc.GetString("cmu-cmtv-already-selected"));
                Offer(matches[0], TimeSpan.FromMinutes(1));
                if (!request.Moderator)
                {
                    _nextFollow = now + TimeSpan.FromMinutes(2);
                    _viewerFollow[request.UserId!] = now + TimeSpan.FromMinutes(3);
                }
                return (HttpStatusCode.OK, Loc.GetString("cmu-cmtv-player-notified"));
            default:
                return (HttpStatusCode.NotFound, Loc.GetString("cmu-cmtv-unknown"));
        }
    }

    public string Direct(string name, TimeSpan hold)
    {
        if (_camera == null)
            return Loc.GetString("cmu-cmtv-offline");
        if (_highlightUntil > _time.CurTime)
            return Loc.GetString("cmu-cmtv-event-live");
        var matches = _players.Sessions.Where(session => session.AttachedEntity.HasValue)
            .Select(session => new Subject(session, session.AttachedEntity!.Value))
            .Where(s => Eligible(s) && Name(s.Body).Equals(name, StringComparison.OrdinalIgnoreCase))
            .Take(2).ToArray();
        if (matches.Length != 1)
            return Loc.GetString("cmu-cmtv-name-required");
        if (matches[0] == _live || matches[0] == _pending)
            return Loc.GetString("cmu-cmtv-already-selected");
        Offer(matches[0], hold);
        return Loc.GetString("cmu-cmtv-player-notified");
    }

    private void ResetCommands()
    {
        _nextFollow = _nextFix = _nextList = default;
        _viewerFollow.Clear();
        _viewerFix.Clear();
        _linkCodes.Clear();
        _shownMissions.Clear();
    }
}
