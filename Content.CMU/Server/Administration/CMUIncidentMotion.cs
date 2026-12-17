using System.Linq;
using System.Numerics;
using Content.Server.GameTicking;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Content.Shared.Ghost.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs.Components;
using Content.Shared.Standing;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Player;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;
using static Content.Shared.Administration.Logs.CMUIncidentScene;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private GameTicker _ticker = default!;

    // Keep one rolling buffer for all incidents. No per-log recording jobs or per-tick database writes.
    private const int MaxSamples = 450000;
    private const int HistoryMinutes = 10;
    private readonly Queue<MotionFrame> _history = new();
    private int _historyRound;
    private int _samples;
    private DateTime _nextFrame;
    internal sealed record MotionFrame(DateTime At, MotionPoint[] People);
    internal readonly record struct MotionPoint(int Key, int Map, Vector2 Position, byte Facing, bool Prone,
        string Name, string Prototype, string? Doll);

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = DateTime.UtcNow;
        if (now < _nextFrame)
            return;
        _nextFrame = now.AddMilliseconds(SampleMs);
        if (!_config.GetCVar(CCVars.AdminLogsEnabled) || _ticker.RoundId == 0)
        {
            _history.Clear();
            _samples = 0;
            return;
        }

        RecordMotion(_ticker.RoundId, CaptureMotion(now));
    }

    internal MotionFrame CaptureMotion(DateTime now)
    {
        var people = new List<MotionPoint>();
        var query = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out _, out var transform, out var meta))
        {
            if (transform.MapID == MapId.Nullspace || meta.EntityPrototype == null || HasComp<GhostComponent>(uid) ||
                _containers.IsEntityInContainer(uid) || TerminatingOrDeleted(uid))
                continue;
            var pos = _transform.GetWorldPosition(uid);
            if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y))
                continue;
            var angle = _transform.GetWorldRotation(uid).Theta;
            var facing = unchecked((byte) (int) Math.Round(angle * 256 / Math.Tau));
            var prone = TryComp<StandingStateComponent>(uid, out var state) && !state.Standing;
            var doll = TryComp<HumanoidProfileComponent>(uid, out var human) &&
                       _prototypes.TryIndex<SpeciesPrototype>(human.Species, out var species)
                ? species.DollPrototype.Id : null;
            var name = meta.EntityName;
            people.Add(new MotionPoint(GetNetEntity(uid).Id, (int) transform.MapID, pos, facing, prone,
                name.Length <= 80 ? name : name[..80], meta.EntityPrototype.ID, doll));
        }
        return new MotionFrame(now, people.ToArray());
    }

    internal void RecordMotion(int round, MotionFrame frame)
    {
        if (round != _historyRound)
        {
            _history.Clear();
            _samples = 0;
            _historyRound = round;
        }
        if (frame.People.Length > 0)
        {
            _history.Enqueue(frame);
            _samples += frame.People.Length;
        }
        while (_history.TryPeek(out var oldest) &&
               (_samples > MaxSamples || oldest.At < frame.At.AddMinutes(-HistoryMinutes)))
            _samples -= _history.Dequeue().People.Length;
    }

    internal CMUReplayTrack[] ReadMotion(int round, SharedAdminLog log, out bool limited)
    {
        limited = false;
        if (round != _historyRound || log.Points is not { Length: > 0 } points)
            return [];

        var center = points[0];
        var corner = new Vector2(center.X - Radius, center.Y - Radius);
        var tracks = new Dictionary<int, (MotionPoint Person, List<CMUMotionSample> Samples)>();
        foreach (var frame in _history)
        {
            var millis = (frame.At - log.Date).TotalMilliseconds;
            if (millis < -RadiusMs)
                continue;
            if (millis > RadiusMs)
                break;
            foreach (var person in frame.People)
            {
                var relative = person.Position - corner;
                if (person.Map != center.Map || relative.X < 0 || relative.Y < 0 ||
                    relative.X >= Width || relative.Y >= Width)
                    continue;
                if (!tracks.TryGetValue(person.Key, out var track))
                {
                    if (tracks.Count >= MaxTracks)
                    {
                        limited = true;
                        continue;
                    }
                    tracks.Add(person.Key, track = (person, new List<CMUMotionSample>()));
                }

                track.Samples.Add(new CMUMotionSample((short) Math.Round(millis), (short) (relative.X * 32),
                    (short) (relative.Y * 32), person.Facing, person.Prone));
            }
        }

        return tracks.Values.Select(pair => new CMUReplayTrack(pair.Person.Key, pair.Person.Name,
            pair.Person.Prototype, pair.Person.Doll, pair.Samples.ToArray())).ToArray();
    }
}
