using Content.Client.Weather;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.Light.Components;
using Content.Shared.StatusEffectNew.Components;
using Content.Shared.Weather;
using Robust.Client.Audio;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.PlanetSky;

/// <summary>
/// Plays the map's <see cref="CMUMapAmbienceComponent"/> sounds. The ambience layer always plays, full outdoors and
/// quieter and muffled indoors; the outdoor layer only plays near open sky. Outdoors means a tile weather can reach
/// within a few tiles, found the same way weather sounds find theirs, with walls in between muffling it. While a
/// weather with its own sound is on the map, both fade out and let it take over, then fade back when it ends.
/// </summary>
public sealed partial class CMUMapAmbienceSystem : EntitySystem
{
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private MapSystem _map = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private WeatherSystem _weather = default!;

    private const int SearchRadius = 3;
    private const float FadePerSecond = 0.5f;
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(0.25);
    private static readonly Vector2i[] Neighbours = { new(1, 0), new(-1, 0), new(0, 1), new(0, -1) };

    private readonly Queue<TileRef> _frontier = new();
    private readonly HashSet<Vector2i> _visited = new();

    private EntityUid? _ambienceStream;
    private EntityUid? _outdoorStream;
    private EntityUid? _streamMap;
    private TimeSpan _nextCheck;
    private bool _outdoors;
    private bool _weatherPlaying;
    private float _occlusion;

    /// <summary>0 indoors, 1 outdoors, eased between.</summary>
    private float _outdoorFade;

    /// <summary>0 while weather has taken over, 1 otherwise, eased between.</summary>
    private float _weatherFade;

    public override void Shutdown()
    {
        base.Shutdown();
        Stop();
    }

    private void Stop()
    {
        _ambienceStream = _audio.Stop(_ambienceStream);
        _outdoorStream = _audio.Stop(_outdoorStream);
        _streamMap = null;
        _outdoorFade = 0;
        _weatherFade = 0;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (!_timing.IsFirstTimePredicted)
            return;

        if (_player.LocalEntity is not { } player ||
            Transform(player) is not { MapUid: { } map } xform ||
            !TryComp(map, out CMUMapAmbienceComponent? ambience))
        {
            Stop();
            return;
        }

        if (_streamMap != map)
        {
            Stop();
            _streamMap = map;
            _nextCheck = TimeSpan.Zero;
        }

        if (_timing.RealTime >= _nextCheck)
        {
            _nextCheck = _timing.RealTime + CheckInterval;
            _outdoors = TryFindOutdoors(xform, out _occlusion);
            _weatherPlaying = WeatherPlaying(map);
        }

        _outdoorFade = Step(_outdoorFade, _outdoors, frameTime);
        _weatherFade = Step(_weatherFade, !_weatherPlaying, frameTime);

        // Indoors the ambience keeps playing, quieter and muffled as if heard through the walls.
        var ambienceGain = _weatherFade * (ambience.IndoorGain + (1f - ambience.IndoorGain) * _outdoorFade);
        var ambienceOcclusion = _outdoors ? _occlusion : ambience.IndoorOcclusion;
        UpdateLayer(ref _ambienceStream, ambience.Ambience, ambienceGain, ambienceOcclusion);
        UpdateLayer(ref _outdoorStream, ambience.Outdoor, _weatherFade * _outdoorFade, _occlusion);
    }

    private static float Step(float value, bool up, float frameTime)
    {
        return Math.Clamp(value + (up ? FadePerSecond : -FadePerSecond) * frameTime, 0f, 1f);
    }

    private void UpdateLayer(ref EntityUid? stream, SoundSpecifier? sound, float gain, float occlusion)
    {
        if (sound == null)
        {
            stream = _audio.Stop(stream);
            return;
        }

        stream ??= _audio.PlayGlobal(sound, Filter.Local(), false, sound.Params.WithLoop(true))?.Entity;
        if (!TryComp(stream, out AudioComponent? audio))
            return;

        _audio.SetGain(stream, gain * SharedAudioSystem.VolumeToGain(sound.Params.Volume), audio);
        audio.Occlusion = occlusion;
    }

    /// <summary>Whether a weather with a sound of its own is on <paramref name="map"/>.</summary>
    private bool WeatherPlaying(EntityUid map)
    {
        var query = EntityQueryEnumerator<WeatherStatusEffectComponent, StatusEffectComponent>();
        while (query.MoveNext(out var weather, out var status))
        {
            if (weather.Sound != null && status.AppliedTo == map)
                return true;
        }

        return false;
    }

    /// <summary>Nearest weather-exposed tile within <see cref="SearchRadius"/>, and the occlusion to it.</summary>
    private bool TryFindOutdoors(TransformComponent xform, out float occlusion)
    {
        occlusion = 0f;
        if (xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return false;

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
            return false;

        var from = _transform.GetMapCoordinates(xform);
        var delta = _transform.ToMapCoordinates(target).Position - from.Position;
        occlusion = _audio.GetOcclusion(from, delta, delta.Length());
        return true;
    }
}
