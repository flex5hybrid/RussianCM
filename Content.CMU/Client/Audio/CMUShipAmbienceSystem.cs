using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Dropship;
using Content.Shared.CCVar;
using Content.Shared.CMU14;
using Content.Shared.CMU14.Audio;
using Content.Shared.CMU14.Dropship.MultiDeck;
using Content.Shared.Damage.Systems;
using Content.Shared.Shuttles.Systems;
using Content.Shared.Wall;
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

/// <summary>Carrier ambience follows the listener's deck, even when the planet has no custom sky.</summary>
public sealed partial class CMUShipAmbienceSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private AreaSystem _areas = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    [Dependency] private CMUFacilityAudioSystem _facility = default!;
    [Dependency] private CMUCombatReportSystem _reports = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    internal enum Room : byte
    {
        OffShip,
        Passage,
        Quarters,
        Engineering,
        Hangar,
        Command,
        Computer,
        Cryo,
        Medical,
    }

    private const string Root = "/Audio/CMU14/Ship/";
    private sealed class Loop(string name)
    {
        public readonly SoundSpecifier Sound = new SoundPathSpecifier(Root + name + ".ogg");
        public EntityUid? Stream;
        public float Gain;
    }

    private readonly Loop _breach = new("breach");
    internal bool Hijacked { get; private set; }
    private readonly Loop _hull = new("hull");
    private readonly Loop _ducts = new("ducts");
    private readonly Dictionary<Room, Loop> _rooms = new()
    {
        [Room.Engineering] = new("drive"),
        [Room.Hangar] = new("bay"),
        [Room.Command] = new("bridge"),
        [Room.Computer] = new("mainframe"),
        [Room.Cryo] = new("cryo"),
        [Room.Medical] = new("coolant"),
    };

    private float _volume;
    private float Output => _volume * _reports.AmbienceGain * CMUAmbienceMix.Master;
    private readonly HashSet<EntityUid> _inFlight = new();
    private EntityUid? _resonance;
    private float _resonanceGain;
    private TimeSpan _nextResonance;
    private TimeSpan _shockAt;
    private TimeSpan _shockUntil;
    private EntityUid? _detail;
    private float _detailGain;
    private string? _lastDetail;
    private TimeSpan _nextDetail;
    private TimeSpan _nextRoomCheck;
    internal Room CurrentRoom { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        SubscribeLocalEvent<WallComponent, DamageChangedEvent>(OnWallDamage);
        SubscribeLocalEvent<DropshipComponent, ComponentShutdown>(OnDropshipShutdown);
        Subs.CVar(_cfg, CCVars.AmbienceVolume, gain => _volume = gain, true);
    }

    public override void Shutdown()
    {
        StopAll();
        base.Shutdown();
    }

    private void StopAll()
    {
        Stop(_hull);
        Stop(_breach);
        Hijacked = false;
        Stop(_ducts);
        foreach (var loop in _rooms.Values)
            Stop(loop);

        _detail = _audio.Stop(_detail);
        _resonance = _audio.Stop(_resonance);
        _inFlight.Clear();
        _shockUntil = _nextResonance = TimeSpan.Zero;
        _lastDetail = null;
        CurrentRoom = Room.OffShip;
        _nextRoomCheck = TimeSpan.Zero;
    }

    private void Stop(Loop loop)
    {
        loop.Stream = _audio.Stop(loop.Stream);
        loop.Gain = 0f;
    }

    // Only examine area prototypes on tagged carrier grids. A docked dropship can have the same faction.
    private Room GetRoom()
    {
        if (_player.LocalEntity is not { } listener ||
            !TryComp(listener, out TransformComponent? xform) || xform.GridUid is not { } grid ||
            !HasComp<ShipFactionComponent>(grid) || HasComp<DropshipComponent>(grid) || HasComp<DropshipDeckComponent>(grid))
            return Room.OffShip;

        return _areas.TryGetArea(xform.Coordinates, out _, out var area)
            ? Classify(area.ID)
            : Room.Passage;
    }

    // Area IDs are stable across translations. Unlabelled decks retain the base hull and duct loops.
    internal static Room Classify(string id)
    {
        bool Has(string part) => id.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (Has("Hypersleep") || Has("Cryo"))
            return Room.Cryo;
        if (Has("AICore") || Has("Airoom") || Has("Telecomms") || Has("Computerlab"))
            return Room.Computer;
        if (Has("Medbay") || Has("Medical") || Has("Morgue") || Has("Research") || Has("Chemroom"))
            return Room.Medical;
        if (Has("FlightDeck") || Has("Hangar") || Has("VehicleBay") || Has("VehicleStorage") || Has("Requisitions"))
            return Room.Hangar;
        if (Has("FuelPumps") || Has("Engineering") || Has("GeneratorRoom") || Has("Atmos") || Has("SubDeck"))
            return Room.Engineering;
        if (Has("CombatInformationCenter") || Has("CommandCic") || Has("IntelRoom") || Has("Navigation"))
            return Room.Command;
        if (Has("Crew") || Has("Quarters") || Has("Bunks") || Has("ReflectionRoom"))
            return Room.Quarters;

        return Room.Passage;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_volume <= 0 || _player.LocalEntity == null)
        {
            if (CurrentRoom != Room.OffShip || _hull.Gain > 0 || _breach.Gain > 0)
                StopAll();
            return;
        }

        var now = _timing.CurTime;
        if (now >= _nextRoomCheck)
        {
            _nextRoomCheck = now + TimeSpan.FromSeconds(0.2);
            var room = GetRoom();
            if (room != CurrentRoom && room != Room.OffShip)
                _nextDetail = now + TimeSpan.FromSeconds(_random.NextFloat(8, 19));

            Hijacked = room != Room.OffShip && TryComp(_player.LocalEntity, out TransformComponent? listener) &&
                HasComp<CMUHijackAcousticsComponent>(listener.MapUid);
            CurrentRoom = room;
            if (room != Room.OffShip)
                ListenForLanding(now);
        }

        if (CurrentRoom == Room.OffShip && _hull.Gain == 0 && _breach.Gain == 0)
            return;

        // The hull fades last so a deck transition never restarts the motors.
        var (hull, air) = CurrentRoom switch
        {
            Room.OffShip => (0f, 0f),
            Room.Engineering => (0.15f, 0.048f),
            Room.Hangar => (0.13f, 0.075f),
            Room.Quarters => (0.072f, 0.034f),
            Room.Medical or Room.Cryo => (0.074f, 0.044f),
            Room.Command or Room.Computer => (0.087f, 0.043f),
            _ => (0.113f, 0.061f),
        };

        // Loss of local power stops forced air and equipment; distant structural vibration persists.
        var power = _facility.Powered;
        var vibration = 1f + 0.055f * MathF.Sin((float) now.TotalSeconds * 0.71f);
        if (now >= _shockAt && now < _shockUntil)
        {
            var t = (float) (now - _shockAt).TotalSeconds;
            vibration += 0.58f * MathF.Exp(-1.55f * t) * (1f + 0.36f * MathF.Sin(t * 21));
        }

        Mix(_breach, Hijacked ? .125f : 0f, frameTime * .055f);
        if (Hijacked)
            air *= .35f;
        Mix(_hull, hull * (power ? 1f : 0.44f), frameTime * 0.055f, vibration);
        Mix(_ducts, power ? air : 0f, frameTime * 0.055f);
        foreach (var (room, loop) in _rooms)
            Mix(loop, power && room == CurrentRoom ? 0.08f : 0f, frameTime * 0.06f);

        if (TryComp(_resonance, out AudioComponent? response))
            _audio.SetGain(_resonance, _resonanceGain * Output, response);

        if (CurrentRoom == Room.OffShip && _hull.Gain == 0 && _breach.Gain == 0)
        {
            StopAll();
            return;
        }

        if (CurrentRoom != Room.OffShip && now >= _nextDetail)
            PlayDetail(now);
        if (TryComp(_detail, out AudioComponent? detail))
            _audio.SetGain(_detail, _detailGain * Output * MathF.Min(1, _hull.Gain / 0.07f), detail);
    }

    private void OnDropshipShutdown(Entity<DropshipComponent> ent, ref ComponentShutdown args)
    {
        _inFlight.Remove(ent.Owner);
    }

    // Only a transition observed during this visit can produce a landing. Entering a
    // hangar full of parked craft or joining late must never trigger a burst of sounds.
    private void ListenForLanding(TimeSpan now)
    {
        if (!TryComp(_player.LocalEntity, out TransformComponent? listener))
            return;

        var query = EntityQueryEnumerator<DropshipComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var ship, out var xf))
        {
            if (ship.State is FTLState.Travelling or FTLState.Arriving)
            {
                _inFlight.Add(uid);
                continue;
            }

            if (!_inFlight.Remove(uid) || xf.MapID != listener.MapID || ship.Crashed)
                continue;

            var distance = (_transform.GetWorldPosition(listener) - _transform.GetWorldPosition(xf)).Length();
            if (distance < 65)
                Resonate(now, "bulkhead", 0.18f * (1 - distance / 85f), 0.68f);
        }
    }

    private void OnWallDamage(Entity<WallComponent> wall, ref DamageChangedEvent args)
    {
        if (CurrentRoom == Room.OffShip || !args.DamageIncreased || _timing.CurTime < _nextResonance ||
            LifeStage(wall.Owner) < EntityLifeStage.Initialized ||
            !TryComp(_player.LocalEntity, out TransformComponent? listener) ||
            !TryComp(wall.Owner, out TransformComponent? xf) || listener.GridUid != xf.GridUid)
            return;

        var distance = (_transform.GetWorldPosition(listener) - _transform.GetWorldPosition(xf)).Length();
        if (distance < 16)
            Resonate(_timing.CurTime, "strain", 0.14f * (1 - distance / 20f), _random.NextFloat(0.73f, 0.94f));
    }

    private void Resonate(TimeSpan now, string name, float gain, float pitch)
    {
        if (now < _nextResonance || _volume <= 0 || Exists(_resonance))
            return;

        _shockAt = now;
        _shockUntil = now + TimeSpan.FromSeconds(2.4);
        _nextResonance = now + TimeSpan.FromSeconds(4);
        _resonanceGain = gain;
        var parameters = AudioParams.Default.WithPitchScale(pitch)
            .WithVolume(SharedAudioSystem.GainToVolume(gain * Output));
        _resonance = _audio.PlayGlobal(new SoundPathSpecifier(Root + name + ".ogg"), Filter.Local(), false, parameters)?.Entity;
    }

    private void Mix(Loop loop, float target, float step, float modulation = 1f)
    {
        loop.Gain = target > loop.Gain ? MathF.Min(target, loop.Gain + step) : MathF.Max(target, loop.Gain - step);
        if (loop.Gain <= 0)
        {
            if (loop.Stream != null)
                Stop(loop);
            return;
        }

        var gain = loop.Gain * Output * modulation;
        if (!TryComp(loop.Stream, out AudioComponent? audio))
        {
            // The engine wraps the play offset by loop length. Returning to a room resumes its ongoing sound.
            var parameters = AudioParams.Default.WithLoop(true)
                .WithPlayOffset((float) _timing.CurTime.TotalSeconds)
                .WithVolume(SharedAudioSystem.GainToVolume(gain));
            loop.Stream = _audio.PlayGlobal(loop.Sound, Filter.Local(), false, parameters)?.Entity;
            return;
        }

        _audio.SetGain(loop.Stream, gain, audio);
    }

    private void PlayDetail(TimeSpan now)
    {
        var (accent, interval) = CurrentRoom switch
        {
            Room.Engineering => ("spool", 22),
            Room.Hangar => ("gantry", 37),
            Room.Command => ("telemetry", 42),
            Room.Computer => ("relay", 36),
            Room.Cryo or Room.Medical => ("purge", 48),
            Room.Quarters => ("strain", 78),
            _ => ("bleed", 44),
        };

        if (Hijacked)
        {
            accent = "strain";
            interval = 13;
        }

        _nextDetail = now + TimeSpan.FromSeconds(interval * _random.NextFloat(0.72f, 1.43f));
        if (TryComp(_detail, out AudioComponent? _))
            return;

        var name = _random.Next(5) switch
        {
            0 => "bulkhead",
            1 => "strain",
            _ => accent,
        };
        if (name == _lastDetail)
            name = name == "strain" ? "bulkhead" : "strain";

        if (!_facility.Powered && name is not ("bulkhead" or "strain"))
            name = _lastDetail == "strain" ? "bulkhead" : "strain";

        _lastDetail = name;
        _detailGain = _random.NextFloat(0.075f, 0.115f) * (CurrentRoom == Room.Quarters ? 0.5f : 1f);
        var parameters = AudioParams.Default.WithPitchScale(_random.NextFloat(0.93f, 1.04f))
            .WithVolume(SharedAudioSystem.GainToVolume(_detailGain * Output));
        _detail = _audio.PlayGlobal(new SoundPathSpecifier(Root + name + ".ogg"), Filter.Local(), false, parameters)?.Entity;
    }
}
