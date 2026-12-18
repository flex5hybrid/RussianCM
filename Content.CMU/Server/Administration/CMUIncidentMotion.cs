using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Hands.Components;
using Content.Shared.DoAfter;
using Content.Shared.Body;
using Content.Shared.Item;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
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
    private DateTime _nextPose;
    private readonly HashSet<EntityUid> _trackedActors = new();
    private readonly HashSet<EntityUid> _movedActors = new();

    internal readonly record struct MotionPose(int Key, int Map, Vector2 Position, byte Facing, bool Prone);
    internal sealed record MotionFrame(DateTime At, MotionPoint[] People, ProjectilePoint[]? Projectiles = null,
        Delivery[]? Heard = null, MotionPose[]? Poses = null, HandPoint? Hand = null, FlashPoint[]? Flashes = null);
    internal sealed record HandPoint(int Key, CMUSceneGear[] Items);
    internal readonly record struct MotionPoint(int Key, int Map, Vector2 Position, byte Facing, bool Prone,
        string Name, string Prototype, string? Doll, CMUSceneGear[]? Hands = null, byte Progress = 0, bool Vehicle = false,
        CMUReplayBody? Body = null, CMURadioState? Radio = null, CMURadioState? Pack = null, int Outfit = -1,
        int Portrait = -1);

    // Store an outfit only when a visible slot changes. Motion pages refer to that
    // immutable snapshot by index, including while the wearer is far from any log.
    private readonly List<CMUSceneGear> _wornScratch = new();
    private readonly Dictionary<EntityUid, int> _lastOutfit = new();
    internal readonly List<CMUSceneGear[]> Outfits = new();

    // Profiles change much less often than movement. Keep old versions for rewinding,
    // even after the character despawns. Inventory and injuries have separate timelines.
    private readonly Dictionary<EntityUid, int> _lastPortrait = new();
    internal readonly List<CMUSceneActor> Portraits = new();

    private void InitializePortraits()
    {
        SubscribeLocalEvent<HumanoidProfileComponent, ApplyOrganProfileDataEvent>(InvalidatePortrait);
        SubscribeLocalEvent<HumanoidProfileComponent, ApplyOrganMarkingsEvent>(InvalidatePortrait);
    }

    private void InvalidatePortrait<T>(Entity<HumanoidProfileComponent> ent, ref T args)
        => _lastPortrait.Remove(ent.Owner);

    private int PortraitIndex(EntityUid uid)
    {
        if (_lastPortrait.TryGetValue(uid, out var index))
            return index;
        var portrait = CapturePortrait(uid);
        if (portrait.Skin == null)
            return -1;
        _lastPortrait[uid] = Portraits.Count;
        Portraits.Add(portrait);
        return Portraits.Count - 1;
    }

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
        {
            if (now >= _nextPose && _movedActors.Count > 0)
            {
                var movement = CaptureMovement();
                if (movement.Length != 0)
                    RecordMotion(_ticker.RoundId, new MotionFrame(now, [], Poses: movement));
                _nextPose = now.AddMilliseconds(SampleMs / 4);
            }
            return;
        }
        _nextFrame = now.AddMilliseconds(SampleMs);
        _nextPose = now.AddMilliseconds(SampleMs / 4);
        var frame = CaptureMotion(now) with { Projectiles = _projectiles.ToArray(), Heard = _heard.Count == 0 ? null : _heard.ToArray() };
        if (_flashes.Count > 0)
        {
            frame = frame with { Flashes = _flashes.ToArray() };
            _flashes.Clear();
        }
        _heard.Clear();
        QueueTerrain(frame);
        RecordMotion(_ticker.RoundId, frame);
        _projectiles.Clear();
    }

    // Wildlife, uncontrolled xenos and bodies stay in the same history as players.
    private bool RecordsMovement(EntityUid uid) => HasComp<MobStateComponent>(uid);

    // Record actual changes of heading and position between the more expensive full
    // snapshots. Multiple movement events in one tick produce one world-space pose.
    internal MotionPose[] CaptureMovement()
    {
        var poses = new List<MotionPose>(_movedActors.Count);
        foreach (var uid in _movedActors)
        {
            if (TerminatingOrDeleted(uid) || !TryComp(uid, out TransformComponent? transform) ||
                transform.MapID == MapId.Nullspace || _containers.IsEntityInContainer(uid))
                continue;
            var pos = _transform.GetWorldPosition(uid);
            if (!float.IsFinite(pos.X) || !float.IsFinite(pos.Y))
                continue;
            var facing = unchecked((byte) (int) Math.Round(_transform.GetWorldRotation(uid).Theta * 256 / Math.Tau));
            var prone = TryComp<StandingStateComponent>(uid, out var state) && !state.Standing;
            poses.Add(new(GetNetEntity(uid).Id, (int) transform.MapID, pos, facing, prone));
        }
        _movedActors.Clear();
        return poses.ToArray();
    }

    internal MotionFrame CaptureMotion(DateTime now)
    {
        _trackedActors.Clear();
        _movedActors.Clear();
        var people = new List<MotionPoint>();
        var query = EntityQueryEnumerator<MobStateComponent, TransformComponent, MetaDataComponent>();
        while (query.MoveNext(out var uid, out _, out var transform, out var meta))
        {
            if (transform.MapID == MapId.Nullspace || meta.EntityPrototype == null ||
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
            var detailed = doll != null || HasComp<ActorComponent>(uid) || HasComp<CMUHumanMedicalComponent>(uid);
            _trackedActors.Add(uid);
            people.Add(new MotionPoint(GetNetEntity(uid).Id, (int) transform.MapID, pos, facing, prone,
                name.Length <= 80 ? name : name[..80], meta.EntityPrototype.ID, doll, detailed ? CaptureHands(uid) : null,
                detailed ? _actions.CMUReplayProgress(uid) : (byte) 0, Body: detailed ? CaptureBody(uid) : null,
                Radio: detailed ? CaptureRadio(uid) : null, Pack: detailed ? CapturePack(uid) : null,
                Outfit: doll == null ? -1 : CaptureOutfit(uid), Portrait: doll == null ? -1 : PortraitIndex(uid)));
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
            _trackedActors.Add(uid);
            people.Add(new(GetNetEntity(uid).Id, (int) transform.MapID, pos, facing, false,
                name.Length > 80 ? name[..80] : name, meta.EntityPrototype.ID, null, Vehicle: true));
        }
    }

    private void Wielded(Entity<TransformComponent> weapon, ref ItemWieldedEvent args) => RecordHands(args.User);
    private void Lowered(Entity<TransformComponent> weapon, ref ItemUnwieldedEvent args) => RecordHands(args.User);

    // A weapon can be raised, fired and lowered between two inventory snapshots.
    private void RecordHands(EntityUid user)
    {
        if (_historyRound == 0 || _ticker.RoundId != _historyRound || !_trackedActors.Contains(user) ||
            !_config.GetCVar(CCVars.AdminLogsEnabled) || TerminatingOrDeleted(user))
            return;
        RecordMotion(_historyRound, new(DateTime.UtcNow, [], Hand: new(GetNetEntity(user).Id, CaptureHands(user))));
    }

    private CMUSceneGear HeldVisual(EntityUid item, string id, string prototype, string? prefix, byte location)
    {
        var wielded = TryComp<WieldableComponent>(item, out var wieldable) && wieldable.Wielded;
        return new(id, prototype, prefix, location, wielded);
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
                (items ??= new(2)).Add(HeldVisual(held.Value, id, proto.ID, item.HeldPrefix, (byte) hand.Location));
            if (items?.Count >= 4)
                break;
        }
        return items?.ToArray() ?? [];
    }

    public override void Shutdown()
    {
        ShutdownTerrain();
        ResetHistory();
        base.Shutdown();
    }

    private void ResetHistory()
    {
        _history.Clear();
        _flashes.Clear();
        _trackedActors.Clear();
        _movedActors.Clear();
        _nextFrame = default;
        _projectiles.Clear();
        _pages.Clear();
        ClearTerrain();
        ClearGround();
        _lastOutfit.Clear();
        Outfits.Clear();
        _lastPortrait.Clear();
        Portraits.Clear();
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
        if (frame.People.Length > 0 || frame.Projectiles is { Length: > 0 } || frame.Heard is { Length: > 0 } ||
            frame.Poses is { Length: > 0 } || frame.Hand != null || frame.Flashes is { Length: > 0 })
            _history.Add(frame);
    }

    internal async Task<MotionFrame[]> ReplayFrames(int round, DateTime center, CancellationToken token)
    {
        if (round != _historyRound)
            return [];
        // Include samples on both sides of each boundary. Otherwise opening the next
        // section can briefly hide everyone whose first sample arrives after the cursor.
        var start = center.AddMilliseconds(-RadiusMs - SampleMs * 2);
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
        out bool limited, int follow = 0, int radius = Radius, IReadOnlyList<CMUSceneGear[]>? outfits = null,
        IReadOnlyList<CMUSceneActor>? portraits = null)
    {
        limited = false;
        var center = log.Points![0];
        var corner = new Vector2(center.X - radius, center.Y - radius);
        var width = radius * 2 + 1;
        var movement = new Dictionary<int, List<CMUMotionSample>>();
        var tracks = new Dictionary<int, (MotionPoint Person, List<CMUMotionSample> Samples,
            List<CMUHandChange> Hands, List<CMUBodyChange> Bodies, List<CMUHandChange> Worn,
            List<CMUPortraitChange> Portraits)>();
        foreach (var frame in frames)
        {
            var millis = (frame.At - log.Date).TotalMilliseconds;
            if (millis < -RadiusMs - SampleMs * 2)
                continue;
            if (millis > RadiusMs + SampleMs * 2)
                break;
            if (frame.Hand is { } change && tracks.TryGetValue(change.Key, out var held) &&
                (held.Hands.Count == 0 || !held.Hands[^1].Items.AsSpan().SequenceEqual(change.Items)))
                held.Hands.Add(new((short) Math.Round(millis), change.Items));
            if (frame.Poses != null)
            {
                foreach (var pose in frame.Poses)
                {
                    var relative = pose.Position - corner;
                    if (!tracks.ContainsKey(pose.Key) || pose.Map != center.Map || relative.X < 0 || relative.Y < 0 ||
                        relative.X >= width || relative.Y >= width)
                        continue;
                    if (!movement.TryGetValue(pose.Key, out var poses))
                        movement[pose.Key] = poses = new();
                    poses.Add(new((short) Math.Round(millis), (short) (relative.X * 32),
                        (short) (relative.Y * 32), pose.Facing, pose.Prone));
                }
            }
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
                    tracks.Add(person.Key, track = (person, [], [], [], [], []));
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
                if (portraits != null && person.Portrait >= 0 && person.Portrait < portraits.Count &&
                    (track.Portraits.Count == 0 || !ReferenceEquals(track.Portraits[^1].Portrait, portraits[person.Portrait])))
                    track.Portraits.Add(new CMUPortraitChange((short) Math.Round(millis), portraits[person.Portrait]));
                track.Samples.Add(new CMUMotionSample((short) Math.Round(millis), (short) (relative.X * 32),
                    (short) (relative.Y * 32), person.Facing, person.Prone, person.Progress));
            }
        }

        return tracks.Values.Select(pair => new CMUReplayTrack(pair.Person.Key, pair.Person.Name,
            pair.Person.Prototype, pair.Person.Doll, RefineMotion(pair.Samples, movement.GetValueOrDefault(pair.Person.Key)),
            pair.Hands.ToArray(),
            pair.Person.Vehicle, pair.Bodies.ToArray(), pair.Worn.ToArray(), pair.Portraits.ToArray())).ToArray();
    }

    private static CMUMotionSample[] RefineMotion(List<CMUMotionSample> samples, List<CMUMotionSample>? poses)
    {
        if (poses == null || samples.Count < 2)
            return samples.ToArray();

        var result = new List<CMUMotionSample>(samples.Count + poses.Count) { samples[0] };
        var j = 0;
        for (var i = 1; i < samples.Count; i++)
        {
            var a = samples[i - 1];
            var b = samples[i];
            var gap = b.Millis - a.Millis;
            while (j < poses.Count && poses[j].Millis < b.Millis)
            {
                var pose = poses[j++];
                // A position-only frame cannot restore an actor across a recording gap.
                if (pose.Millis <= result[^1].Millis || gap > CMUIncidentReplay.MaxMotionGapMs)
                    continue;
                var progress = a.Progress;
                if (progress > 0 && b.Progress >= progress)
                    progress += (byte) Math.Round((b.Progress - progress) * (pose.Millis - a.Millis) / (double) gap);
                result.Add(pose with { Progress = progress });
            }
            result.Add(b);
        }
        return result.ToArray();
    }
}
