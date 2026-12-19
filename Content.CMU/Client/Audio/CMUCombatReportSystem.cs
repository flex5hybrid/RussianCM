using Content.Client.CMU14.PlanetSky;
using Content.Shared._RMC14.Areas;
using Content.Shared.CMU14.Audio;
using Content.Shared.Projectiles;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.CMU14.Audio;

public sealed partial class CMUCombatReportSystem : EntitySystem
{
    [Dependency] private CMUClientAudioBudgetSystem _budget = default!;
    [Dependency] private CMUAcousticSpaceSystem _space = default!;
    [Dependency] private AreaSystem _areas = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;

    // Robust's queue takes the maximum first, so the earliest report sorts highest.
    private readonly PriorityQueue<(CMUCombatReportEvent Report, TimeSpan Due)> _pending =
        new(Comparer<(CMUCombatReportEvent Report, TimeSpan Due)>.Create((a, b) => b.Due.CompareTo(a.Due)));
    private readonly List<EntityUid> _shots = new();
    private readonly List<EntityUid> _blasts = new();
    private TimeSpan _nextEcho;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        SubscribeNetworkEvent<CMUCombatReportEvent>(OnReport);
        SubscribeAllEvent<ImpactEffectEvent>(OnHardImpact);
        SubscribeLocalEvent<AudioComponent, ComponentInit>(OnWarning);
    }

    private void OnReport(CMUCombatReportEvent ev)
    {
        var blast = ev.Kind is CMUReportKind.Blast or CMUReportKind.Shell;
        if (_pending.Count >= (blast ? 64 : 56) || !TryLocate(ev, out _, out _, out var distance))
            return;

        var height = ev.Levels * 3.5f;
        var delay = CMUReportMix.Delay(MathF.Sqrt(distance * distance + height * height));
        _pending.Add((ev, _timing.CurTime + TimeSpan.FromSeconds(delay)));
    }

    private bool TryLocate(CMUCombatReportEvent ev, out EntityCoordinates origin,
        out MapCoordinates listener, out float distance)
    {
        origin = default;
        listener = default;
        distance = 0;
        if (_player.LocalEntity is not { } player || !TryComp(player, out TransformComponent? xform) ||
            !TryGetEntity(ev.Origin.NetEntity, out var map) || xform.MapUid != map)
            return false;

        origin = GetCoordinates(ev.Origin);
        listener = _transform.GetMapCoordinates(xform);
        distance = (_transform.ToMapCoordinates(origin).Position - listener.Position).Length();
        return distance <= ev.Range;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_incomingShells.Count > 0)
            PlayWarnings();
        if (_timing.IsFirstTimePredicted)
            CheckClosePass(frameTime);
        while (_pending.Count > 0 && _pending.Peek().Due <= _timing.CurTime)
            Play(_pending.Take().Report);
    }

    private void Play(CMUCombatReportEvent ev)
    {
        if (!TryLocate(ev, out var origin, out var listener, out var distance))
            return;

        var blast = ev.Kind is CMUReportKind.Blast or CMUReportKind.Shell;
        var playing = blast ? _blasts : _shots;
        var limit = blast ? 8 : 16;
        for (var i = playing.Count - 1; i >= 0; i--)
        {
            if (!Exists(playing[i]))
                playing.RemoveAt(i);
        }

        // A barrage may exhaust the far-report voices, but nearby impacts must still
        // refresh the short ambient duck and can use the separate debris budget.
        if (playing.Count >= limit && (!blast || distance >= 15f))
            return;

        var delta = _transform.ToMapCoordinates(origin).Position - listener.Position;
        var walls = _audio.GetOcclusion(listener, delta, distance);
        var enclosed = _space.Enclosed(listener);
        if (blast)
            CloseBlast(ev, origin, distance, walls, enclosed);
        if (playing.Count >= limit)
            return;

        var zone = _areas.TryGetArea(listener, out _, out var area)
            ? CMUColonySoundscape.AreaLayer(area.ID)
            : null;
        var mix = CMUReportMix.Calculate(ev.Kind, distance, ev.Near, ev.Range, ev.Enclosed,
            enclosed, ev.AcrossFloors, walls, zone, ev.Levels, ev.Barriers);

        var pitch = mix.Pitch * _random.NextFloat(0.954f, 1.055f);
        if (mix.Body != null)
        {
            var custom = mix.Body is "rifle" or "blast" or "shell" ? ev.Custom : null;
            Emit(custom ?? Sample(mix.Body), mix.Gain, pitch);
        }

        // Reflections share a short cooldown so a squad firing in unison leaves room for direct sound.
        if (playing.Count < limit && mix.EchoGain > 0 && _timing.CurTime >= _nextEcho)
        {
            _nextEcho = _timing.CurTime + TimeSpan.FromMilliseconds(115);
            Emit(Sample(mix.Echo), mix.EchoGain, blast ? pitch * 0.74f : pitch);
        }

        void Emit(ResolvedSoundSpecifier clip, float gain, float speed)
        {
            if (!_budget.CanPlayTransient(clip))
                return;

            gain *= AmbienceGain;
            // Use the engine for panning and moving wall occlusion. Distance is already in the mix.
            var parameters = AudioParams.Default.WithMaxDistance(ev.Range)
                .WithRolloffFactor(0).WithPitchScale(speed).WithVolume(SharedAudioSystem.GainToVolume(gain));
            if (_audio.PlayStatic(clip, Filter.Local(), origin, false, parameters) is { } played)
                playing.Add(played.Entity);
        }
    }

    private ResolvedSoundSpecifier Sample(string name) => new ResolvedPathSpecifier(name == "rifle"
        ? "/Audio/CMU14/Colony/report.ogg"
        : $"/Audio/CMU14/Combat/{name}{_random.Next(2)}.ogg");
}
