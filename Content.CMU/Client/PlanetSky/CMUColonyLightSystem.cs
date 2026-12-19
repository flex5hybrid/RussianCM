using Content.Client.Power.APC;
using Content.Client.Power.Components;
using Content.Client.Power.SMES;
using Content.Client.Power.Visualizers;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Power;
using Content.Shared.CCVar;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.GameTicking;
using Content.Shared.Light.Components;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.PlanetSky;

/// <summary>Animate energy only. Reactor switches, bulb state and power loss still own Enabled.</summary>
public sealed partial class CMUColonyLightSystem : EntitySystem
{
    [Dependency] private IEyeManager _eyes = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedGameTicker _ticker = default!;
    [Dependency] private SharedPointLightSystem _lights = default!;
    [Dependency] private SpriteSystem _sprites = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private CMUCombatParticleSystem _particles = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IConfigurationManager _cfg = default!;

    private readonly HashSet<Entity<PointLightComponent>> _nearby = new();
    private readonly HashSet<Entity<DamageableComponent>> _equipment = new();
    private readonly Dictionary<EntityUid, LightState> _active = new();
    private readonly HashSet<EntityUid> _seen = new();
    private TimeSpan _nextScan;
    private TimeSpan _nextFrame;
    private TimeSpan _nextSpark;
    private MapId _lastMap;

    private sealed class LightState
    {
        public float Original;
        public float Applied;
        public bool Street;
        public bool Inverse;
        public bool Fire;
        public bool Fault;
    }

    public override void FrameUpdate(float frameTime)
    {
        var now = _timing.CurTime;
        var eye = _eyes.CurrentEye.Position;
        if (eye.MapId == _lastMap && now < _nextFrame)
            return;
        _nextFrame = now + TimeSpan.FromSeconds(.055);
        var animated = !_cfg.GetCVar(CCVars.DisableFlashEffect) && !_cfg.GetCVar(CCVars.ReducedMotion);
        if (eye.MapId != _lastMap || now >= _nextScan)
        {
            _lastMap = eye.MapId;
            _nextScan = now + TimeSpan.FromSeconds(.46);
            Scan(eye, animated);
        }

        var solar = CMUColonyClock.SolarTime(_ticker.RoundDuration());
        var seconds = (float) now.TotalSeconds;
        foreach (var (uid, state) in _active)
        {
            if (!TryComp(uid, out PointLightComponent? light))
                continue;

            // An authoritative update or another visualizer supersedes our last sample.
            if (state.Applied != light.Energy)
                state.Original = light.Energy;

            var seed = GetNetEntity(uid).GetHashCode() & 255;
            var gain = state.Street ? StreetGain(solar, seed) : 1f;
            if (animated && state.Fire)
                gain *= FireGain(seconds, seed);
            if (animated && state.Fault)
                gain *= FaultGain(seconds, seed);

            if (!light.Enabled)
                gain = 1;
            else if (!Powered(uid))
                gain = 0;

            _lights.SetEnergy(uid, state.Original * gain, light);
            state.Applied = light.Energy;
            if (state.Street)
                StreetSprite(uid, state.Inverse, light.Enabled && gain > .12f);
        }
    }

    private void Scan(MapCoordinates eye, bool animated)
    {
        _seen.Clear();
        _nearby.Clear();
        _equipment.Clear();
        if (eye.MapId != MapId.Nullspace && _map.TryGetMap(eye.MapId, out var map))
        {
            var cycle = TryComp(map, out CMUMapAmbienceComponent? sky) && sky.DayCycle;
            _lookup.GetEntitiesInRange(eye, 24, _nearby);
            foreach (var (uid, light) in _nearby)
            {
                if (!light.Enabled || !TryComp(uid, out TransformComponent? xform) || !xform.Anchored)
                    continue;

                var id = MetaData(uid).EntityPrototype?.ID;
                var street = cycle && id is ("RMCStreetlight" or "AU14Streetlight");
                var fire = animated && HasComp<TileFireComponent>(uid);
                var fault = animated && (street || HasComp<PoweredLightComponent>(uid) ||
                    HasComp<RMCReactorPoweredLightComponent>(uid)) && Damaged(uid);
                if (!street && !fire && !fault)
                    continue;

                _seen.Add(uid);
                if (!_active.TryGetValue(uid, out var state))
                    _active.Add(uid, state = new LightState { Original = light.Energy, Applied = light.Energy });
                state.Street = street;
                state.Inverse = id == "AU14Streetlight";
                state.Fire = fire;
                state.Fault = fault;
            }

            if (animated && _timing.CurTime >= _nextSpark)
            {
                _nextSpark = _timing.CurTime + TimeSpan.FromSeconds(1);
                _lookup.GetEntitiesInRange(eye, 12, _equipment);
                MapCoordinates? spark = null;
                var best = int.MinValue;
                foreach (var (uid, damage) in _equipment)
                {
                    if (!TryComp(uid, out TransformComponent? xform) || !xform.Anchored ||
                        !(_active.TryGetValue(uid, out var state) && state.Fault ||
                          HasComp<RMCApcComponent>(uid) || HasComp<ApcVisualsComponent>(uid) ||
                          HasComp<SmesComponent>(uid) || HasComp<CableVisualizerComponent>(uid)) ||
                        _damage.GetTotalDamage((uid, damage)) < 5 || !Powered(uid) ||
                        TryComp(uid, out PointLightComponent? light) && !light.Enabled ||
                        !TryComp(uid, out SpriteComponent? sprite) || !sprite.Visible || sprite.ContainerOccluded)
                        continue;

                    // Rotate among damaged fixtures rather than repeatedly sparking the first in view.
                    var priority = HashCode.Combine(uid, (int) _timing.CurTime.TotalSeconds);
                    if (priority <= best)
                        continue;
                    best = priority;
                    spark = _transform.GetMapCoordinates(xform);
                }

                if (spark is { } point)
                {
                    _particles.ElectricalSparks(point);
                    _nextSpark = _timing.CurTime + TimeSpan.FromSeconds(1.5 + (best & 7) * .31);
                }
            }
        }

        foreach (var (uid, state) in _active)
        {
            if (_seen.Contains(uid))
                continue;
            Restore(uid, state);
            _active.Remove(uid);
        }
    }

    private bool Damaged(EntityUid uid) =>
        TryComp(uid, out DamageableComponent? damage) && _damage.GetTotalDamage((uid, damage)) >= 5;

    private bool Powered(EntityUid uid) =>
        !TryComp(uid, out ApcPowerReceiverComponent? receiver) ||
        !receiver.PowerDisabled && (!receiver.NeedsPower || receiver.Powered);

    private void StreetSprite(EntityUid uid, bool inverse, bool on)
    {
        // AU14 maps "light" to the unlit layer, RMC maps it to the lit layer.
        if (TryComp(uid, out SpriteComponent? sprite) &&
            _sprites.LayerMapTryGet((uid, sprite), "light", out var index, false))
            _sprites.LayerSetVisible((uid, sprite), index, inverse != on);
    }

    private void Restore(EntityUid uid, LightState state)
    {
        if (!TryComp(uid, out PointLightComponent? light))
            return;
        if (state.Applied == light.Energy)
            _lights.SetEnergy(uid, state.Original, light);
        if (state.Street)
            StreetSprite(uid, state.Inverse, light.Enabled && Powered(uid));
    }

    public override void Shutdown()
    {
        foreach (var (uid, state) in _active)
            Restore(uid, state);
        _active.Clear();
        base.Shutdown();
    }

    internal static float StreetGain(float solar, int seed)
    {
        var delay = .014f * (seed / 255f - .5f);
        var twilight = Math.Clamp((MathF.Abs(solar - .5f) - .22f + delay) / .065f, 0, 1);
        return twilight * twilight * (3 - 2 * twilight);
    }

    internal static float FireGain(float seconds, int seed) =>
        1 + .066f * MathF.Sin(seconds * 6.2f + seed) + .039f * MathF.Sin(seconds * 10.14f + seed * .42f);

    internal static float FaultGain(float seconds, int seed)
    {
        var cycle = (seconds + seed) % (3.6f + (seed & 7) * .4f);
        return 1 - .55f * Math.Max(0, 1 - MathF.Abs(cycle - .19f) / .19f)
                 - .27f * Math.Max(0, 1 - MathF.Abs(cycle - .51f) / .1f);
    }
}
