using Content.Shared._RMC14.Dropship;
using Content.Shared.CMU14;
using Content.Shared.CMU14.Audio;
using Content.Shared.CMU14.Dropship.MultiDeck;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Client.CMU14.Audio;
using Content.Client.Weather;
using Content.Shared.CCVar;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.CMU14.ZLevelBuilding;
using Content.Shared.GameTicking;
using Content.Shared.Light.Components;
using Content.Shared.StatusEffectNew.Components;
using Content.Shared.Weather;
using Content.Shared._RMC14.Areas;
using Robust.Client.Audio;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Configuration;
using Robust.Shared.Map.Components;
using Robust.Shared.Map;
using Robust.Shared.Player;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.PlanetSky;

/// <summary>Local colony mix shared across connected levels. Environmental queries run four times per second.</summary>
public sealed partial class CMUMapAmbienceSystem : EntitySystem
{
    [Dependency] private SharedGameTicker _ticker = default!;
    [Dependency] private ITileDefinitionManager _tiles = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WeatherSystem _weather = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private AreaSystem _areas = default!;
    [Dependency] private IRobustRandom _random = default!;

    [Dependency] private CMUFacilityAudioSystem _facility = default!;
    [Dependency] private CMUCombatReportSystem _reports = default!;
    [Dependency] private CMUCombatParticleSystem _particles = default!;
    [Dependency] private CMUWindSystem _wind = default!;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(.15);
    private EntityUid? _gridUid;
    private bool _sealed;
    private bool _covered;
    private bool _fading;
    internal bool Isolated => _sealed;
    internal float TargetOf(string name) => _layers.TryGetValue(name, out var layer) ? layer.Target : 0f;

    private readonly Dictionary<string, Layer> _layers = new();
    private sealed class Layer(SoundSpecifier sound)
    {
        public readonly SoundSpecifier Sound = sound;
        public EntityUid? Stream;
        public float Gain;
        public float Target;
        public float Occlusion;
    }

    private float _volume;
    private float _windSpeed;
    private float Output => _volume * _reports.AmbienceGain * CMUAmbienceMix.Master;
    private string? _colony;
    private EntityUid? _mapUid;
    private TimeSpan _nextCheck;
    private TimeSpan _nextDetail;
    private string? _lastDetail;
    private EntityUid? _detail;
    private float _detailGain;
    internal string? LocalLayer { get; private set; }
    internal string? WeatherLayer { get; private set; }
    internal string? Bed { get; private set; }

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        Subs.CVar(_cfg, CCVars.AmbienceVolume, gain => _volume = gain, true);
        _overlays.AddOverlay(new CMUShiftOverlay(EntityManager, _player, _ticker));
    }

    public override void Shutdown()
    {
        _overlays.RemoveOverlay<CMUShiftOverlay>();
        Stop();
        base.Shutdown();
    }

    private void Stop()
    {
        foreach (var layer in _layers.Values)
            _audio.Stop(layer.Stream);

        _layers.Clear();
        _detail = _audio.Stop(_detail);
        _lastDetail = null;
        LocalLayer = WeatherLayer = Bed = _colony = null;
        _mapUid = _gridUid = null;
        _covered = _sealed = _fading = false;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_volume <= 0 || _player.LocalEntity is not { } player ||
            !TryComp(player, out TransformComponent? xform) || xform.MapUid is not { } map)
        {
            if (_mapUid != null || _layers.Count != 0)
                Stop();
            return;
        }

        var now = _timing.CurTime;
        if (!TryComp(map, out CMUMapAmbienceComponent? ambience))
        {
            if (_layers.Count == 0 && _mapUid == null)
                return;
            if (!_fading)
            {
                FadeOut();
                _mapUid = _gridUid = null;
                _colony = Bed = LocalLayer = WeatherLayer = null;
                _fading = true;
            }
        }
        else if (_mapUid != map || _gridUid != xform.GridUid || now >= _nextCheck ||
                 _colony != ambience.ColonyMapId)
        {
            if (_colony != ambience.ColonyMapId || _gridUid != xform.GridUid)
            {
                CancelDetail();
                _colony = ambience.ColonyMapId;
                _nextDetail = now + TimeSpan.FromSeconds(_random.NextFloat(12, 28));
            }

            _fading = false;
            _mapUid = map;
            _gridUid = xform.GridUid;
            _nextCheck = now + CheckInterval;
            foreach (var layer in _layers.Values)
                layer.Target = 0;
            Sample(map, xform, ambience);
        }

        var output = Output;
        var wildlife = _particles.WildlifeActivity;
        // Removing completed fades during enumeration is supported by Dictionary.
        foreach (var (name, layer) in _layers)
        {
            var response = CMUColonySoundscape.Response(name, _facility.Powered, wildlife, _windSpeed);
            layer.Gain = CMUAmbienceMix.Approach(layer.Gain, layer.Target * response, frameTime,
                _sealed || _fading || response == 0);
            if (layer.Gain <= 0)
            {
                _audio.Stop(layer.Stream);
                _layers.Remove(name);
                continue;
            }

            var gain = layer.Gain * output * CMUAmbienceMix.Trim(name);
            if (!TryComp(layer.Stream, out AudioComponent? audio))
            {
                var parameters = layer.Sound.Params.WithLoop(true).WithPlayOffset((float) now.TotalSeconds)
                    .WithVolume(SharedAudioSystem.GainToVolume(gain));
                layer.Stream = _audio.PlayGlobal(layer.Sound, Filter.Local(), false, parameters)?.Entity;
                if (!TryComp(layer.Stream, out audio))
                    continue;
            }

            _audio.SetGain(layer.Stream, gain, audio);
            audio.Occlusion = layer.Occlusion;
        }

        if (_lastDetail != null && TryComp(_detail, out AudioComponent? detail))
        {
            var response = CMUColonySoundscape.Response(_lastDetail, _facility.Powered, wildlife, _windSpeed);
            if (response == 0)
                _detail = _audio.Stop(_detail);
            else
                _audio.SetGain(_detail, output * _detailGain * response, detail);
        }
    }

    // A street or storm can ask for a loop already used by the planet. Never stack identical audio.
    private void Request(string name, float gain, float occlusion = 0, SoundSpecifier? sound = null)
    {
        if (gain < 0.001f)
            return;

        if (!_layers.TryGetValue(name, out var layer))
        {
            layer = new Layer(sound ?? new SoundPathSpecifier(CMUColonySoundscape.Path(name)));
            _layers.Add(name, layer);
        }

        if (gain > layer.Target)
        {
            layer.Target = gain;
            layer.Occlusion = occlusion;
        }
    }

    private void CancelDetail()
    {
        _detail = _audio.Stop(_detail);
        _lastDetail = null;
    }

    private void FadeOut()
    {
        CancelDetail();
        foreach (var layer in _layers.Values)
            layer.Target = 0;
    }

    // Use the listener's physical grid even when a gunner is looking through a remote camera.
    internal bool IsCabin(EntityUid? grid, EntityUid? map) =>
        HasComp<DropshipComponent>(grid) || HasComp<DropshipDeckComponent>(grid) ||
        HasComp<ShipFactionComponent>(grid) || HasComp<CMUCabinAcousticsComponent>(map);

    private void Sample(EntityUid map, TransformComponent xform, CMUMapAmbienceComponent ambience)
    {
        CMUColonySoundscape.Profiles.TryGetValue(ambience.ColonyMapId, out var profile);
        Bed = profile?.Bed;
        var environment = profile?.Environment;
        var area = _areas.TryGetArea(xform.Coordinates, out _, out var proto)
            ? CMUColonySoundscape.AreaLayer(proto.ID)
            : null;
        WeatherLayer = LocalLayer = null;
        if (xform.GridUid is not { } grid || IsCabin(grid, map))
        {
            _sealed = _covered = true;
            FadeOut();
            return;
        }

        var underground = HasComp<ZGeneratedStoneComponent>(map) ||
            TryComp(map, out CMUZLevelMapComponent? level) && level.Depth < 0 ||
            environment == ColonyEnvironment.Underground || area == "karst";
        var isolated = underground || environment == ColonyEnvironment.Sealed;
        var covered = isolated || !Exposed(grid, xform);
        if (covered != _covered || isolated != _sealed)
        {
            CancelDetail();
            _nextDetail = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(12, 28));
        }
        _sealed = isolated;
        _covered = covered;
        // Only a true exterior tile gets wildlife. A nearby street must not turn a closed room into a forest.
        var open = covered ? 0f : 1f;
        var occlusion = covered ? ambience.IndoorOcclusion : 0f;
        _windSpeed = covered ? 0 : _wind.Velocity(_transform.GetMapCoordinates(xform)).Length();
        var weather = SampleWeather(map, isolated, covered);
        var outdoors = open * (1 - 0.65f * weather);
        var throughWalls = occlusion;
        var baseGain = covered ? Math.Min(.14f, ambience.IndoorGain) : 1f;
        if (ambience.Ambience is { } background && (!covered || environment == ColonyEnvironment.Sealed ||
            environment == ColonyEnvironment.Underground))
        {
            var layer = background is SoundPathSpecifier path && path.Path.ToString() == "/Audio/Ambience/Objects/engine_hum.ogg"
                ? "engine"
                : "background";
            Request(layer, Math.Min(.13f, SharedAudioSystem.VolumeToGain(background.Params.Volume)) *
                (1 - 0.45f * weather), throughWalls, background);
        }
        if (ambience.Outdoor is { } wind)
            Request("wind", Math.Min(.10f, SharedAudioSystem.VolumeToGain(wind.Params.Volume)) * outdoors, occlusion);

        var day = CMUColonySoundscape.DayWeight(CMUColonyClock.SolarTime(_ticker.RoundDuration()), ambience.DayCycle);
        LocalLayer = underground ? "karst" : area;
        if (LocalLayer == null && ambience.TerrainSounds && open > 0)
            LocalLayer = SampleTerrain(xform);

        var wildlife = environment is ColonyEnvironment.Wild || profile == null;
        if (LocalLayer == "traffic" && environment is not (ColonyEnvironment.City or null))
            LocalLayer = null;
        if (LocalLayer == "leaves" && !wildlife && environment != ColonyEnvironment.Sealed)
            LocalLayer = null;

        if (covered && LocalLayer is "leaves" or "traffic" or "breakers" or "rapids" or "dunes" or "permafrost")
            LocalLayer = null;

        if (profile != null)
        {
            // Sealed stations and underground colonies carry their own atmosphere into every room.
            var interior = environment is ColonyEnvironment.Sealed or ColonyEnvironment.Underground;
            var distance = interior ? 1f : underground ? 0f :
                profile.Bed is "habitat" or "liftshaft" or "pistons" or "borer" ? baseGain : open;
            var filter = interior ? 0 : throughWalls;
            Request(profile.Bed, 0.106f * distance * (1 - weather * 0.34f), filter);
            var activity = (interior ? 1 : open) * (1 - weather * 0.82f);
            Request(profile.Day, activity * day * 0.092f, filter);
            Request(profile.Night, activity * (1 - day) * 0.076f, filter);
            Detail(profile, covered, day, weather);
        }

        if (LocalLayer == "traffic")
            Request("traffic", outdoors * (0.029f + 0.091f * day), occlusion);
        else if (LocalLayer == "leaves" && wildlife && ambience.TerrainSounds)
        {
            Request("leaves", 0.077f * outdoors, occlusion);
            if (ambience.DayCycle || profile == null)
                Request("woodland", 0.145f * outdoors * (ambience.DayCycle ? day : 1), occlusion);
            if (profile != null)
                Request("crickets", 0.085f * outdoors * (ambience.DayCycle ? 1 - day : 0.45f), occlusion);
        }
        else if (LocalLayer is "breakers" or "rapids" or "dunes" or "permafrost")
            Request(LocalLayer, 0.096f * baseGain, throughWalls);
        else if (LocalLayer != null)
            Request(LocalLayer, 0.096f);
        else if (covered && profile != null)
            Request("Ship/ducts", 0.047f * (1 - open));

        if (LocalLayer == "rapids" && wildlife && ambience.DayCycle)
            Request("marsh", 0.087f * outdoors * (1 - day), occlusion);
    }

    private float SampleWeather(EntityUid map, bool sheltered, bool covered)
    {
        WeatherLayer = null;
        if (sheltered)
            return 0;

        var strength = 0f;
        SoundSpecifier? direct = null;
        var directId = string.Empty;
        var query = EntityQueryEnumerator<WeatherStatusEffectComponent, StatusEffectComponent>();
        while (query.MoveNext(out var uid, out var weather, out var status))
        {
            if (status.AppliedTo != map)
                continue;

            var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
            var amount = _weather.GetWeatherPercent((uid, status)) * CMUColonySoundscape.Severity(id);
            var layer = CMUColonySoundscape.WeatherLayer(id, covered);
            if (amount <= strength || layer == null && weather.Sound == null)
                continue;

            strength = amount;
            direct = weather.Sound;
            directId = id;
            WeatherLayer = layer;
        }

        // One envelope owns both the authored exterior and the rain heard through the roof.
        if (!covered && direct != null)
        {
            var gain = Math.Min(.12f, SharedAudioSystem.VolumeToGain(direct.Params.Volume));
            Request("weather/" + directId, gain * strength, sound: direct);
        }
        if (WeatherLayer != null)
        {
            var gain = WeatherLayer == "tinroof" ? .074f : covered ? 0 : direct != null ? .036f : .094f;
            Request(WeatherLayer, gain * strength);
        }

        return strength;
    }

    private void Detail(CMUColonySoundscape profile, bool covered, float day, float weather)
    {
        var now = _timing.CurTime;
        if (now < _nextDetail)
            return;

        _nextDetail = now + TimeSpan.FromSeconds(_random.NextFloat(32, 81));
        var pair = LocalLayer switch
        {
            "karst" => ("drips", "rockfall"),
            "Ship/mainframe" or "Ship/coolant" => ("Ship/relay", "Ship/purge"),
            "pistons" or "borer" => ("Ship/spool", "Ship/bleed"),
            "Ship/bay" => ("Ship/gantry", "Ship/strain"),
            _ when covered && profile.Environment != ColonyEnvironment.Sealed => ("Ship/bleed", "Ship/strain"),
            _ => (profile.Detail, profile.Alternate),
        };

        var name = _random.NextFloat(0, 1) < 0.3f + 0.4f * day ? pair.Item1 : pair.Item2;
        if (name == _lastDetail)
            name = name == pair.Item1 ? pair.Item2 : pair.Item1;
        var response = CMUColonySoundscape.Response(name, _facility.Powered, _particles.WildlifeActivity, _windSpeed);
        if (response <= 0)
            return;

        _lastDetail = name;
        _detailGain = _random.NextFloat(0.082f, 0.124f) * (1 - weather * 0.7f);
        if (name == "foghorn")
            _detailGain *= 1.48f;
        var parameters = AudioParams.Default.WithPitchScale(_random.NextFloat(0.92f, 1.07f))
            .WithVolume(SharedAudioSystem.GainToVolume(_detailGain * Output * response));
        _detail = _audio.PlayGlobal(new SoundPathSpecifier(CMUColonySoundscape.Path(name)),
            Filter.Local(), false, parameters)?.Entity;
    }

    private string? SampleTerrain(TransformComponent xform)
    {
        if (xform.GridUid is not { } uid || !TryComp(uid, out MapGridComponent? grid))
            return null;

        var center = _map.GetTileRef(uid, grid, xform.Coordinates).GridIndices;
        var plants = 0;
        var streets = 0;
        var water = 0;
        var snow = 0;
        var sand = 0;
        for (var x = -4; x <= 4; x += 2)
        for (var y = -4; y <= 4; y += 2)
        {
            var tile = _map.GetTileRef(uid, grid, center + new Vector2i(x, y));
            if (!_tiles.TryGetDefinition(tile.Tile.TypeId, out var def))
                continue;

            bool Has(string text) => def.ID.Contains(text, StringComparison.OrdinalIgnoreCase);
            if (Has("Grass") || Has("Jungle"))
                plants++;
            else if (Has("Asphalt") || Has("Pavement") || Has("Sidewalk"))
                streets++;
            else if (Has("Water"))
                water++;
            else if (Has("Snow") || Has("PlanetIce"))
                snow++;
            else if (Has("Sand"))
                sand++;
        }

        if (water >= 3)
            return "rapids";
        if (plants >= 4)
            return "leaves";
        if (streets >= 3)
            return "traffic";
        if (snow >= 4)
            return "permafrost";
        return sand >= 5 ? "dunes" : null;
    }

    private bool Exposed(EntityUid gridUid, TransformComponent listener)
    {
        if (!TryComp(gridUid, out MapGridComponent? grid))
            return false;
        var tile = _map.GetTileRef(gridUid, grid, listener.Coordinates);
        return _weather.CanWeatherAffect((gridUid, grid, CompOrNull<RoofComponent>(gridUid)), tile);
    }
}
