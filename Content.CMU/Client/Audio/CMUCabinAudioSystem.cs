using Content.Shared.CCVar;
using Content.Shared.CMU14.Audio;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Audio;

public sealed class CMUCabinAudioSystem : EntitySystem
{
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private CMUCombatReportSystem _reports = default!;
    [Dependency] private IGameTiming _timing = default!;
    private const string Root = "/Audio/CMU14/Vehicle/";
    private readonly Track[] _tracks = [new("hull"), new("diesel"), new("tracks")];
    private float _volume;
    private float _load;
    private EntityUid? _cabin;
    private TimeSpan _nextHit;
    internal EntityUid? ActiveCabin => _cabin;
    private sealed class Track(string name)
    {
        public readonly SoundSpecifier Clip = new SoundPathSpecifier(Root + name + ".ogg");
        public EntityUid? Stream;
        public float Gain;
    }

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        UpdatesAfter.Add(typeof(AudioSystem));
        Subs.CVar(_cfg, CCVars.AmbienceVolume, value => _volume = value, true);
        SubscribeNetworkEvent<CMUArmorSoundEvent>(OnImpact);
        SubscribeLocalEvent<CMUHullFilteredComponent, ComponentStartup>(OnRelay);
    }

    private void OnRelay(Entity<CMUHullFilteredComponent> ent, ref ComponentStartup args)
    {
        if (TryComp<AudioComponent>(ent, out var audio))
            audio.Occlusion = 1.65f;
    }

    private void OnImpact(CMUArmorSoundEvent ev)
    {
        if (!TryComp(_player.LocalEntity, out TransformComponent? listener) ||
            !TryGetEntity(ev.Map, out var map) || listener.MapUid != map ||
            !HasComp<CMUCabinAcousticsComponent>(map) || _timing.CurTime < _nextHit)
            return;
        _nextHit = _timing.CurTime + TimeSpan.FromSeconds(.085);
        var (clip, volume) = ev.Sound switch
        {
            CMUArmorSound.Explosive => ("concussion", -6f),
            CMUArmorSound.Penetrator => ("spall", -9f),
            _ => ("knock", -13f),
        };
        _audio.PlayGlobal(new SoundPathSpecifier(Root + clip + ".ogg"), Filter.Local(), false,
            AudioParams.Default.WithVolume(volume));
    }

    public override void FrameUpdate(float frameTime)
    {
        // The engine listens through the camera. With a remote eye, spatial sounds bypass the
        // interior relay. Apply the hull after the engine has calculated ordinary obstruction.
        if (!TryComp(_player.LocalEntity, out TransformComponent? body) ||
            !HasComp<CMUCabinAcousticsComponent>(body.MapUid))
            return;

        var map = _audio.GetListenerCoordinates().MapId;
        if (map == body.MapID || map == Robust.Shared.Map.MapId.Nullspace)
            return;

        var query = EntityQueryEnumerator<AudioComponent, TransformComponent>();
        while (query.MoveNext(out var audio, out var transform))
        {
            if (!audio.Global && transform.MapID == map && (audio.Flags & AudioFlags.NoOcclusion) == 0)
                audio.Occlusion = MathF.Max(1.65f, audio.Occlusion);
        }
    }

    public override void Update(float frameTime)
    {
        if (!TryComp(_player.LocalEntity, out TransformComponent? listener) || _volume <= 0)
        {
            Stop();
            return;
        }
        var tank = TryComp(listener.MapUid, out CMUCabinAcousticsComponent? cabin) && cabin.Tank;
        if (!tank && _cabin == null)
            return;
        if (tank)
            _cabin = listener.MapUid;
        var running = tank && cabin!.Running;
        _load = CMUAmbienceMix.Approach(_load, running ? cabin!.Load / 8f : 0, frameTime);
        var volume = _volume * CMUAmbienceMix.Master * _reports.AmbienceGain;
        var finished = true;
        for (var i = 0; i < _tracks.Length; i++)
        {
            var track = _tracks[i];
            var target = i switch
            {
                0 => !tank ? 0f : running ? .105f + .05f * _load : .043f,
                1 => running ? .20f + .055f * _load : 0f,
                _ => running ? .15f * _load + (cabin!.Rough ? .07f : 0f) : 0f,
            };
            track.Gain = CMUAmbienceMix.Approach(track.Gain, target, frameTime, !tank);
            if (track.Gain <= 0)
            {
                if (track.Stream != null)
                    track.Stream = _audio.Stop(track.Stream);
                continue;
            }

            finished = false;
            var gain = volume * track.Gain;
            if (TryComp(track.Stream, out AudioComponent? audio))
                _audio.SetGain(track.Stream, gain, audio);
            else
                track.Stream = _audio.PlayGlobal(track.Clip, Filter.Local(), false,
                    AudioParams.Default.WithLoop(true).WithVolume(SharedAudioSystem.GainToVolume(gain)))?.Entity;
        }
        if (finished)
            _cabin = null;
    }

    private void Stop()
    {
        if (_cabin == null)
            return;
        foreach (var track in _tracks)
        {
            track.Stream = _audio.Stop(track.Stream);
            track.Gain = 0;
        }
        _load = 0;
        _cabin = null;
    }

    public override void Shutdown()
    {
        Stop();
        base.Shutdown();
    }
}
