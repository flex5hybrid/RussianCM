using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using Content.Client.Power.Components;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Power;
using Content.Shared.Audio;
using Content.Shared.CCVar;
using Content.Shared.CMU14;
using Content.Shared.CMU14.PlanetSky;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Audio;

/// <summary>Listen to real nearby fixtures. One positional loop and one sporadic detail per listener.</summary>
public sealed partial class CMUFacilityAudioSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private AreaSystem _areas = default!;
    [Dependency] private SharedRMCPowerSystem _power = default!;
    [Dependency] private CMUWindSystem _wind = default!;
    [Dependency] private CMUCombatReportSystem _reports = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private const float Range = 6;
    private readonly HashSet<EntityUid> _nearby = new();
    private readonly Dictionary<string, string?> _clips = new();
    private EntityUid? _grid;
    private EntityUid? _stream;
    private EntityUid? _source;
    private EntityUid? _detail;
    private float _volume;
    private float _gain;
    private float _detailGain;
    private TimeSpan _nextSample;
    private TimeSpan _nextDetail;
    private (EntityUid Owner, string Sound)? _target;

    internal bool Powered { get; private set; } = true;
    internal EntityUid? LocalMachine => _target?.Owner;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        Subs.CVar(_cfg, CCVars.AmbienceVolume, gain => _volume = gain, true);
    }

    public override void Shutdown()
    {
        Reset();
        base.Shutdown();
    }

    private void Reset()
    {
        _grid = _source = null;
        _target = null;
        _gain = 0;
        _stream = _audio.Stop(_stream);
        _detail = _audio.Stop(_detail);
        Powered = true;
        _nextSample = _nextDetail = TimeSpan.Zero;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_volume <= 0 || !TryComp(_player.LocalEntity, out TransformComponent? listener) ||
            listener.GridUid is not { } grid ||
            !HasComp<ShipFactionComponent>(grid) && !HasComp<CMUMapAmbienceComponent>(listener.MapUid))
        {
            if (_grid != null)
                Reset();
            return;
        }

        var now = _timing.CurTime;
        if (_grid != grid)
        {
            Reset();
            _grid = grid;
            _nextDetail = now + TimeSpan.FromSeconds(4);
        }

        if (now >= _nextSample)
        {
            _nextSample = now + TimeSpan.FromSeconds(0.45);
            Sample(listener, now);
        }

        var volume = _volume * _reports.AmbienceGain * CMUAmbienceMix.Master;
        if (TryComp(_detail, out AudioComponent? detail))
            _audio.SetGain(_detail, volume * _detailGain, detail);

        // Ramp down the old source before moving the loop across the room.
        var goal = _source != null && _source == _target?.Owner ? 0.083f : 0f;
        _gain += Math.Clamp(goal - _gain, -0.36f * frameTime, 0.18f * frameTime);
        if (_gain == 0)
        {
            if (_stream != null)
                _stream = _audio.Stop(_stream);
            _source = null;
            if (_target is not { } next || !Exists(next.Owner))
                return;

            _source = next.Owner;
            _gain = 0.001f;
            var parameters = AudioParams.Default.WithLoop(true).WithMaxDistance(Range)
                .WithPlayOffset((float) now.TotalSeconds)
                .WithVolume(SharedAudioSystem.GainToVolume(_gain * volume));
            _stream = _audio.PlayEntity(new SoundPathSpecifier("/Audio/Ambience/Objects/" + next.Sound + ".ogg"),
                Filter.Local(), next.Owner, false, parameters)?.Entity;
        }
        else if (TryComp(_stream, out AudioComponent? stream))
            _audio.SetGain(_stream, volume * _gain, stream);
        else
            _gain = 0;
    }

    private void Sample(TransformComponent listener, TimeSpan now)
    {
        var origin = _transform.GetMapCoordinates(listener);
        _nearby.Clear();
        _lookup.GetEntitiesInRange(origin.MapId, origin.Position, Range, _nearby,
            LookupFlags.Uncontained);

        // Area APCs may be outside PVS. Use replicated equipment state in the listener's own room then.
        var powered = ReadPower(listener);
        _target = null;
        var best = Range * Range;
        EntityUid? detail = null;
        var bestDetail = Range * Range;
        var rattle = false;
        foreach (var uid in _nearby)
        {
            if (!TryComp(uid, out TransformComponent? xf) || xf.GridUid != _grid ||
                HasComp<AmbientSoundComponent>(uid) ||
                !TryComp(uid, out MetaDataComponent? meta) || meta.EntityPrototype is not { } proto)
                continue;

            if (!_clips.TryGetValue(proto.ID, out var clip))
                _clips[proto.ID] = clip = FixtureClip(proto.ID);

            // Some wall-mounted vent props are non-physical and have no anchor.
            if (clip == null || !xf.Anchored && clip != "gas_vent")
                continue;

            var distance = Vector2.DistanceSquared(origin.Position, _transform.GetWorldPosition(xf));
            if (clip is "fence" or "drain")
            {
                if (now < _nextDetail || distance >= bestDetail ||
                    clip == "fence" && (_wind.Velocity(origin) == Vector2.Zero ||
                        _wind.Velocity(_transform.GetMapCoordinates(xf)).LengthSquared() < 0.64f))
                    continue;

                bestDetail = distance;
                detail = uid;
                rattle = clip == "fence";
                continue;
            }

            // Keep the current emitter through small changes in relative distance.
            if (_source == uid)
                distance *= 0.7f;
            if (distance >= best)
                continue;

            var running = TryComp(uid, out RMCReactorPoweredLightComponent? neon)
                ? neon.Enabled
                : HasComp<ApcPowerReceiverComponent>(uid) ? _power.IsPowered(uid) : powered;
            if (!running)
                continue;

            best = distance;
            _target = (uid, clip);
        }

        Powered = powered;
        _nearby.Clear();
        if (detail == null || Exists(_detail))
            return;

        _nextDetail = now + TimeSpan.FromSeconds(_random.NextFloat(13, 36));
        var path = rattle ? $"/Audio/Effects/fence_rattle{_random.Next(1, 4)}.ogg" : CMUColonySoundscape.Path("drips");
        _detailGain = rattle ? 0.061f : 0.11f;
        var parameters = AudioParams.Default.WithPitchScale(_random.NextFloat(0.88f, 1.08f))
            .WithVolume(SharedAudioSystem.GainToVolume(_detailGain * _volume * _reports.AmbienceGain * CMUAmbienceMix.Master))
            .WithMaxDistance(Range);
        _detail = _audio.PlayEntity(new SoundPathSpecifier(path), Filter.Local(), detail.Value, false, parameters)?.Entity;
    }

    private bool ReadPower(TransformComponent listener)
    {
        _areas.TryGetArea(listener.Coordinates, out var room, out _);
        if (room is { } area)
        {
            if (area.Comp.AlwaysPowered)
                return true;
            if (TryComp(area.Owner, out RMCAreaPowerComponent? power))
            {
                foreach (var apc in power.Apcs)
                {
                    if (HasComp<RMCApcComponent>(apc))
                        return _power.IsAreaPowered((area.Owner, power), RMCPowerChannel.Equipment);
                }
            }
        }

        var receiverFound = false;
        foreach (var uid in _nearby)
        {
            if (!TryComp(uid, out ApcPowerReceiverComponent? receiver) || !receiver.NeedsPower ||
                !TryComp(uid, out TransformComponent? xf) || !xf.Anchored || xf.GridUid != _grid)
                continue;

            _areas.TryGetArea(xf.Coordinates, out var deviceRoom, out _);
            if (deviceRoom?.Owner != room?.Owner)
                continue;
            if (_power.IsPowered(uid))
                return true;
            receiverFound = true;
        }

        return !receiverFound;
    }

    internal static string? FixtureClip(string id)
    {
        bool Has(string part) => id.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Has("Broken") || Has("Destroyed") || Has("Empty"))
            return null;
        if (Has("Fence"))
            return "fence";
        if (Has("Sink") || Has("Drain"))
            return "drain";
        if (Has("SmallVent") || Has("MachinePropBig") || Has("AirCondition") || Has("VentPump"))
            return "gas_vent";
        if (Has("PowerTransformer") || Has("Substation") || Has("SMES"))
            return "gravity_gen_hum";
        if (Has("SignNeon"))
            return "light_hum";
        if (Has("TelecomServer") || Has("ServerRack") || Has("MessagingServer") || Has("Mainframe"))
            return "server_fans";
        return null;
    }
}
