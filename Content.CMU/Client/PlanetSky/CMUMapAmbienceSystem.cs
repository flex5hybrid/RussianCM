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

    private const int SearchRadius = 3;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.25);
    private static readonly Vector2i[] Neighbours = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    private readonly Queue<TileRef> _frontier = new();
    private readonly HashSet<Vector2i> _visited = new();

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
    private float Output => _volume * _reports.AmbienceGain;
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
        _mapUid = null;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_volume <= 0 || _player.LocalEntity is not { } player ||
            !TryComp(player, out TransformComponent? xform) || xform.MapUid is not { } map ||
            !TryComp(map, out CMUMapAmbienceComponent? ambience))
        {
            if (_mapUid != null)
                Stop();
            return;
        }

        var now = _timing.CurTime;
        if (_colony != ambience.ColonyMapId)
        {
            Stop();
            _colony = ambience.ColonyMapId;
            _nextDetail = now + TimeSpan.FromSeconds(_random.NextFloat(12, 28));
        }

        if (_mapUid != map || now >= _nextCheck)
        {
            _mapUid = map;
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
            var step = frameTime * (response == 0 ? 0.58f : 0.065f);
            layer.Gain += Math.Clamp(layer.Target * response - layer.Gain, -step, step);
            if (layer.Gain <= 0)
            {
                _audio.Stop(layer.Stream);
                _layers.Remove(name);
                continue;
            }

            var gain = layer.Gain * output;
            if (!TryComp(layer.Stream, out AudioComponent? audio))
            {
                var parameters = layer.Sound.Params.WithLoop(true).WithPlayOffset((float) now.TotalSeconds)
                    .WithVolume(SharedAudioSystem.GainToVolume(gain));
                layer.Stream = _audio.PlayGlobal(layer.Sound, Filter.Local(), false, parameters)?.Entity;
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

    private void Sample(EntityUid map, TransformComponent xform, CMUMapAmbienceComponent ambience)
    {
        CMUColonySoundscape.Profiles.TryGetValue(ambience.ColonyMapId, out var profile);
        Bed = profile?.Bed;
        var environment = profile?.Environment;
        var area = _areas.TryGetArea(xform.Coordinates, out _, out var proto)
            ? CMUColonySoundscape.AreaLayer(proto.ID)
            : null;
        var underground = HasComp<ZGeneratedStoneComponent>(map) || environment == ColonyEnvironment.Underground || area == "karst";
        var sealedRoom = underground || environment == ColonyEnvironment.Sealed;
        var occlusion = 0f;
        var open = sealedRoom ? 0f : Exposure(xform, out occlusion);
        var covered = open < 1;
        _windSpeed = sealedRoom ? 0 : _wind.Velocity(_transform.GetMapCoordinates(xform)).Length();
        var weather = SampleWeather(map, sealedRoom, covered);
        var outdoors = open * (1 - 0.65f * weather);
        var throughWalls = open == 0 ? ambience.IndoorOcclusion : occlusion;
        var baseGain = ambience.IndoorGain + (1 - ambience.IndoorGain) * open;
        if (ambience.Ambience is { } background)
        {
            // Fiorina and Corsat keep a legacy engine layer alongside their district loops.
            var layer = background is SoundPathSpecifier path && path.Path.ToString() == "/Audio/Ambience/Objects/engine_hum.ogg"
                ? "engine"
                : "background";
            Request(layer, SharedAudioSystem.VolumeToGain(background.Params.Volume) * baseGain *
                (1 - 0.45f * weather), throughWalls, background);
        }
        if (ambience.Outdoor is { } wind)
            Request("wind", SharedAudioSystem.VolumeToGain(wind.Params.Volume) * outdoors *
                (profile == null ? 1f : 0.38f), occlusion, wind);

        var day = CMUColonySoundscape.DayWeight(CMUColonyClock.SolarTime(_ticker.RoundDuration()), ambience.DayCycle);
        LocalLayer = underground ? "karst" : area;
        if (LocalLayer == null && ambience.TerrainSounds && open > 0)
            LocalLayer = SampleTerrain(xform);

        var wildlife = environment is ColonyEnvironment.Wild || profile == null;
        if (LocalLayer == "traffic" && environment is not (ColonyEnvironment.City or null))
            LocalLayer = null;
        if (LocalLayer == "leaves" && !wildlife && environment != ColonyEnvironment.Sealed)
            LocalLayer = null;

        if (profile != null)
        {
            // Sealed stations and underground colonies carry their own atmosphere into every room.
            var interior = environment is ColonyEnvironment.Sealed or ColonyEnvironment.Underground;
            var distance = interior ? 1f : underground ? 0.14f : baseGain;
            var filter = interior ? 0 : throughWalls;
            Request(profile.Bed, 0.106f * distance * (1 - weather * 0.34f), filter);
            var activity = (interior ? 1 : underground ? 0 : 0.2f + 0.8f * open) * (1 - weather * 0.82f);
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
        var hasSound = false;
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
            hasSound = weather.Sound != null;
            WeatherLayer = layer;
        }

        // WeatherSystem already owns the direct rain/wind stream, including its own occlusion.
        if (WeatherLayer != null)
        {
            var gain = WeatherLayer == "tinroof" ? 0.135f : covered ? 0.035f : hasSound ? 0.056f : 0.12f;
            Request(WeatherLayer, gain * strength, covered && WeatherLayer != "tinroof" ? 1.5f : 0);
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

    /// <summary>Nearest weather-exposed tile within <see cref="SearchRadius"/>, and the occlusion to it.</summary>
    private float Exposure(TransformComponent xform, out float occlusion)
    {
        occlusion = 0f;
        if (xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return 0;

        TryComp(gridUid, out RoofComponent? roof);
        var seed = _map.GetTileRef(gridUid, grid, xform.Coordinates);
        _frontier.Clear();
        _visited.Clear();
        _frontier.Enqueue(seed);

        EntityCoordinates? nearest = null;
        while (_frontier.TryDequeue(out var node))
        {
            if (!_visited.Add(node.GridIndices))
                continue;

            if (_weather.CanWeatherAffect((gridUid, grid, roof), node))
            {
                if (node.GridIndices == seed.GridIndices)
                    return 1;

                nearest = new EntityCoordinates(gridUid, node.GridIndices + grid.TileSizeHalfVector);
                break;
            }

            foreach (var offset in Neighbours)
            {
                var next = node.GridIndices + offset;
                if ((next - seed.GridIndices).Length > SearchRadius || _visited.Contains(next))
                    continue;

                _frontier.Enqueue(_map.GetTileRef(gridUid, grid, next));
            }
        }

        _frontier.Clear();
        _visited.Clear();
        if (nearest is not { } target)
            return 0;

        var from = _transform.GetMapCoordinates(xform);
        var delta = _transform.ToMapCoordinates(target).Position - from.Position;
        occlusion = _audio.GetOcclusion(from, delta, delta.Length());
        return 0.65f / MathF.Max(1, delta.Length());
    }
}
