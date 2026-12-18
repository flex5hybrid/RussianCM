using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Hands.Components;
using Content.Shared.DoAfter;
using Content.Shared.Item;
using Content.Server.GameTicking;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Medical.Core;
using Content.Shared.Ghost.Components;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs.Components;
using Content.Shared.Vehicle.Components;
using Content.Shared.Mech.Components;
using Content.Shared._RMC14.PowerLoader;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Standing;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;
using static Content.Shared.Administration.Logs.CMUIncidentScene;

namespace Content.Server.Administration.Logs;

public sealed partial class CMUIncidentSceneSystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private SharedDoAfterSystem _actions = default!;
    [Dependency] private GameTicker _ticker = default!;

    // Only the current page stays uncompressed. Closed pages are written away from the game thread.
    private readonly List<MotionFrame> _history = new();
    private readonly List<MotionPage> _pages = new();
    private MotionArchive? _archive;
    private int _historyRound;
    private DateTime _nextFrame;
    internal sealed record MotionFrame(DateTime At, MotionPoint[] People, ProjectilePoint[]? Projectiles = null,
        Delivery[]? Heard = null);
    internal readonly record struct MotionPoint(int Key, int Map, Vector2 Position, byte Facing, bool Prone,
        string Name, string Prototype, string? Doll, CMUSceneGear[]? Hands = null, byte Progress = 0, bool Vehicle = false,
        CMUReplayBody? Body = null, CMURadioState? Radio = null, CMURadioState? Pack = null, int Outfit = -1);

    // Store an outfit only when a visible slot changes. Motion pages refer to that
    // immutable snapshot by index, including while the wearer is far from any log.
    private readonly List<CMUSceneGear> _wornScratch = new();
    private readonly Dictionary<EntityUid, int> _lastOutfit = new();
    internal readonly List<CMUSceneGear[]> Outfits = new();

    private int CaptureOutfit(EntityUid uid)
    {
        _wornScratch.Clear();
        CaptureWorn(uid, _wornScratch);
        if (_lastOutfit.TryGetValue(uid, out var index) && Outfits[index].Length == _wornScratch.Count)
        {
            var same = true;
            for (var i = 0; i < _wornScratch.Count; i++)
                same &= _wornScratch[i] == Outfits[index][i];
            if (same)
                return index;
        }

        _lastOutfit[uid] = Outfits.Count;
        Outfits.Add(_wornScratch.ToArray());
        return Outfits.Count - 1;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = DateTime.UtcNow;
        if (!_config.GetCVar(CCVars.AdminLogsEnabled) || _ticker.RoundId == 0)
        {
            ResetHistory();
            return;
        }

        if (_historyRound != _ticker.RoundId)
        {
            ResetHistory();
            _historyRound = _ticker.RoundId;
        }
        CaptureProjectiles(now);
        FlushGround(now);
        SampleTerrain(now);
        if (now < _nextFrame)
            return;
        _nextFrame = now.AddMilliseconds(SampleMs);
        var frame = CaptureMotion(now) with { Projectiles = _projectiles.ToArray(), Heard = _heard.Count == 0 ? null : _heard.ToArray() };
        _heard.Clear();
        QueueTerrain(frame);
        RecordMotion(_ticker.RoundId, frame);
        _projectiles.Clear();
    }

    // A patient can lose their player on death while treatment is still visible on the body.
    private bool RecordsMovement(EntityUid uid) =>
        HasComp<ActorComponent>(uid) || HasComp<CMUHumanMedicalComponent>(uid);

    internal MotionFrame CaptureMotion(DateTime now)
    {
        var people = new List<MotionPoint>();
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out var transform, out var meta))
        {
            if (!RecordsMovement(uid) || transform.MapID == MapId.Nullspace || meta.EntityPrototype == null ||
                HasComp<GhostComponent>(uid) || IsVehicle(uid) ||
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
                name.Length <= 80 ? name : name[..80], meta.EntityPrototype.ID, doll, CaptureHands(uid),
                _actions.CMUReplayProgress(uid), Body: CaptureBody(uid), Radio: CaptureRadio(uid), Pack: CapturePack(uid),
                Outfit: doll == null ? -1 : CaptureOutfit(uid)));
        }
        CaptureVehicles<VehicleComponent>(people);
        CaptureVehicles<MechComponent>(people);
        CaptureVehicles<PowerLoaderComponent>(people);
        return new MotionFrame(now, people.ToArray());
    }

    // A clickable exit inside a vehicle carries both components. A real exit door can
    // have VehicleExit on its own, and should still be drawn as part of the interior.
    private bool IsVehicleMarker(EntityUid uid) =>
        HasComp<VehicleExitComponent>(uid) && HasComp<VehicleComponent>(uid);

    private bool IsVehicle(EntityUid uid) =>
        HasComp<VehicleComponent>(uid) && !IsVehicleMarker(uid) ||
        HasComp<MechComponent>(uid) || HasComp<PowerLoaderComponent>(uid);

    private void CaptureVehicles<T>(List<MotionPoint> people) where T : IComponent
    {
        var query = EntityQueryEnumerator<T, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out var transform, out var meta))
        {
            if (transform.MapID == MapId.Nullspace || meta.EntityPrototype == null || TerminatingOrDeleted(uid) ||
                _containers.IsEntityInContainer(uid) || HasComp<MapGridComponent>(uid) ||
                IsVehicleMarker(uid) ||
                typeof(T) != typeof(VehicleComponent) && HasComp<VehicleComponent>(uid) ||
                typeof(T) == typeof(PowerLoaderComponent) && HasComp<MechComponent>(uid))
                continue;
            var pos = _transform.GetWorldPosition(uid);
            if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y))
                continue;
            var facing = unchecked((byte) (int) Math.Round(_transform.GetWorldRotation(uid).Theta * 256 / Math.Tau));
            var name = meta.EntityName;
            people.Add(new(GetNetEntity(uid).Id, (int) transform.MapID, pos, facing, false,
                name.Length > 80 ? name[..80] : name, meta.EntityPrototype.ID, null, Vehicle: true));
        }
    }

    private CMUSceneGear[] CaptureHands(EntityUid uid)
    {
        if (!TryComp<HandsComponent>(uid, out var hands) || !hands.ShowInHands)
            return [];
        List<CMUSceneGear>? items = null;
        foreach (var (id, hand) in _hands.EnumerateHandsInSortedOrder((uid, hands)))
        {
            if (_hands.TryGetHeldItem((uid, hands), id, out var held, true) &&
                TryComp<ItemComponent>(held, out var item) && MetaData(held.Value).EntityPrototype is { } proto)
                (items ??= new(2)).Add(new(id, proto.ID, item.HeldPrefix, (byte) hand.Location));
            if (items?.Count >= 4)
                break;
        }
        return items?.ToArray() ?? [];
    }

    public override void Shutdown()
    {
        ResetHistory();
        base.Shutdown();
    }

    private void ResetHistory()
    {
        _history.Clear();
        _projectiles.Clear();
        _pages.Clear();
        ClearTerrain();
        ClearGround();
        _lastOutfit.Clear();
        Outfits.Clear();
        _heard.Clear();
        _archive?.Dispose();
        _archive = null;
        _historyRound = 0;
    }

    internal void RecordMotion(int round, MotionFrame frame)
    {
        if (round != _historyRound)
        {
            ResetHistory();
            _historyRound = round;
        }

        if (_history.Count != 0 && (frame.At - _history[0].At).TotalMilliseconds >= RadiusMs * 2)
        {
            _archive ??= new MotionArchive();
            _pages.Add(_archive.Store(_history.ToArray()));
            _history.Clear();
        }
        if (frame.People.Length > 0 || frame.Projectiles is { Length: > 0 } || frame.Heard is { Length: > 0 })
            _history.Add(frame);
    }

    internal async Task<MotionFrame[]> ReplayFrames(int round, DateTime center, CancellationToken token)
    {
        if (round != _historyRound)
            return [];
        var start = center.AddMilliseconds(-RadiusMs);
        var end = center.AddMilliseconds(RadiusMs + SampleMs * 2);
        var tail = _history.Where(f => f.At >= start && f.At <= end).ToArray();
        var pages = _pages.Where(p => p.Last >= start && p.First <= end).ToArray();
        if (pages.Length == 0 || _archive is not { } archive)
            return tail;

        var frames = new List<MotionFrame>();
        foreach (var page in pages)
        {
            token.ThrowIfCancellationRequested();
            // Everything below uses only these snapshots. Keep decompression and filtering
            // off the game thread, even when a test server is between simulation ticks.
            var saved = await archive.Load(page, token).ConfigureAwait(false);
            frames.AddRange(saved.Where(f => f.At >= start && f.At <= end));
        }
        frames.AddRange(tail);
        return frames.ToArray();
    }

    internal static CMUReplayTrack[] BuildTracks(IEnumerable<MotionFrame> frames, SharedAdminLog log,
        out bool limited, int follow = 0, int radius = Radius, IReadOnlyList<CMUSceneGear[]>? outfits = null)
    {
        limited = false;
        var center = log.Points![0];
        var corner = new Vector2(center.X - radius, center.Y - radius);
        var width = radius * 2 + 1;
        var tracks = new Dictionary<int, (MotionPoint Person, List<CMUMotionSample> Samples,
            List<CMUHandChange> Hands, List<CMUBodyChange> Bodies, List<CMUHandChange> Worn)>();
        foreach (var frame in frames)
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
                    relative.X >= width || relative.Y >= width)
                    continue;
                if (!tracks.TryGetValue(person.Key, out var track))
                {
                    if (tracks.Count >= MaxTracks || follow > 0 && person.Key != follow &&
                        tracks.Count == MaxTracks - 1 && !tracks.ContainsKey(follow))
                    {
                        limited = true;
                        continue;
                    }
                    tracks.Add(person.Key, track = (person, [], [], [], []));
                }

                if (person.Doll != null && (track.Bodies.Count == 0 ||
                    !CMUReplayBody.Same(track.Bodies[^1].Body, person.Body)))
                    track.Bodies.Add(new CMUBodyChange((short) Math.Round(millis), person.Body));
                if (person.Hands is { } items && (track.Hands.Count == 0 ||
                    !track.Hands[^1].Items.AsSpan().SequenceEqual(items)))
                    track.Hands.Add(new CMUHandChange((short) Math.Round(millis), items));
                if (outfits != null && person.Outfit >= 0 && person.Outfit < outfits.Count &&
                    (track.Worn.Count == 0 || track.Worn[^1].Items != outfits[person.Outfit]))
                    track.Worn.Add(new CMUHandChange((short) Math.Round(millis), outfits[person.Outfit]));
                track.Samples.Add(new CMUMotionSample((short) Math.Round(millis), (short) (relative.X * 32),
                    (short) (relative.Y * 32), person.Facing, person.Prone, person.Progress));
            }
        }

        return tracks.Values.Select(pair => new CMUReplayTrack(pair.Person.Key, pair.Person.Name,
            pair.Person.Prototype, pair.Person.Doll, pair.Samples.ToArray(), pair.Hands.ToArray(),
            pair.Person.Vehicle, pair.Bodies.ToArray(), pair.Worn.ToArray())).ToArray();
    }
}
