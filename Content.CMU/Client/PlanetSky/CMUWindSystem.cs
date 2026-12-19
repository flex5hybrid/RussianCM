using System.Numerics;
using Content.Shared.CMU14.Audio;
using Content.Shared.CMU14.PlanetSky;
using Content.Shared.CMU14.ZLevelBuilding;
using Content.Shared.CMU14.ZLevels.Core.Components;
using Content.Shared.GameTicking;
using Content.Shared.StatusEffectNew.Components;
using Content.Shared.Weather;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.PlanetSky;

/// <summary>Wind in world tiles per second. All clients sample the same round clock, even on late join.</summary>
public sealed partial class CMUWindSystem : EntitySystem
{
    [Dependency] private CMUAcousticSpaceSystem _space = default!;
    [Dependency] private SharedMapSystem _maps = default!;
    [Dependency] private SharedWeatherSystem _weather = default!;
    [Dependency] private SharedGameTicker _ticker = default!;
    [Dependency] private IGameTiming _timing = default!;

    private EntityUid _lastMap;
    private TimeSpan _lastTime;
    private Sky _lastSample;

    public Vector2 Velocity(MapCoordinates point)
    {
        if (point.MapId == MapId.Nullspace || !_maps.TryGetMap(point.MapId, out var map))
            return Vector2.Zero;

        var sky = Sample(map.Value);
        if (!sky.Outdoor || _space.Enclosed(point))
            return Vector2.Zero;

        // Sample a short upwind fetch only on emission. A roof lip shelters
        // smoke progressively, without rechecking every live particle per frame.
        var upstream = Vector2.Normalize(sky.Wind);
        var exposure = 1f;
        for (var i = 1; i <= 3; i++)
        {
            if (_space.Enclosed(new MapCoordinates(point.Position - upstream * (.32f * i), point.MapId)))
                exposure -= .24f;
        }
        return sky.Wind * exposure;
    }

    internal readonly record struct Sky(bool Outdoor, float Time, float Sun, float Night, float Dawn,
        float Storm, float Rain, float Snow, float Ash, float Sand, bool Woodland, bool City,
        Vector2 Wind, Vector2 Drift);

    // Analytic integral of the prevailing breeze and gusts. Using instantaneous speed * time
    // would make a cloud jump across the viewport every time the wind changes.
    internal static (Vector2 Velocity, Vector2 Drift) Flow(float time, float storm)
    {
        var gust = .36f + .42f * storm;
        var x = .13f * time;
        var y = .084f * time;
        var pulse = .45f * time;
        var velocity = new Vector2(.69f + .24f * MathF.Sin(x) + gust * .45f * MathF.Cos(pulse),
            -.16f + .35f * MathF.Cos(y) + .12f * MathF.Sin(pulse));
        var drift = new Vector2(.69f * time - (.24f / .13f) * MathF.Cos(x) + gust * MathF.Sin(pulse),
            -.16f * time + (.35f / .084f) * MathF.Sin(y) - (.12f / .45f) * MathF.Cos(pulse));
        return (velocity, drift);
    }

    internal static float SnowIntensity(string mapId, string weather, float strength) =>
        CMUClimate.AllowsSnow(mapId) && CMUClimate.IsSnow(weather) ? strength : 0f;

    internal static float ParticleLight(float night) => 1f - .74f * Math.Clamp(night, 0, 1);

    // Stagger visits across lamps. No frame-by-frame randomness or network traffic.
    internal static (int Count, float Fade) MothVisit(int lamp, float time)
    {
        var start = time + (unchecked((uint) lamp * 2654435761u) >> 24) * .134f;
        var period = (uint) (start / 34f);
        var seed = unchecked(((uint) lamp ^ period * 2246822519u) * 3266489917u);
        seed ^= seed >> 16;
        var duration = 4f + ((seed >> 8) & 7);
        var age = start % 34f;
        if ((seed & 7) >= 3 || age >= duration)
            return default;
        var count = ((seed >> 12) & 15) switch { 0 => 3, < 5 => 2, _ => 1 };
        return (count, Math.Clamp(Math.Min(age, duration - age), 0, 1));
    }

    internal Sky Sample(EntityUid map)
    {
        if (map == _lastMap && _timing.CurTime == _lastTime)
            return _lastSample;

        _lastMap = map;
        _lastTime = _timing.CurTime;
        _lastSample = default;
        if (!TryComp(map, out CMUMapAmbienceComponent? ambience) || HasComp<ZGeneratedStoneComponent>(map) ||
            TryComp(map, out CMUZLevelMapComponent? level) && level.Depth < 0)
            return default;
        CMUColonySoundscape.Profiles.TryGetValue(ambience.ColonyMapId, out var profile);
        if (profile?.Environment is ColonyEnvironment.Sealed or ColonyEnvironment.Underground)
            return default;

        var storm = 0f;
        var rain = 0f;
        var snow = 0f;
        var ash = profile?.Bed == "caldera" ? .36f : 0f;
        var sand = 0f;
        var weather = EntityQueryEnumerator<WeatherStatusEffectComponent, StatusEffectComponent>();
        while (weather.MoveNext(out var uid, out _, out var status))
        {
            if (status.AppliedTo != map)
                continue;

            var id = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
            var amount = _weather.GetWeatherPercent((uid, status)) * CMUColonySoundscape.Severity(id);
            // Match the audio mix. Covered rain maps to tinroof, spores stay mist.
            var layer = CMUColonySoundscape.WeatherLayer(id, true);
            if (layer == null)
                continue;

            storm = Math.Max(storm, amount);
            switch (layer)
            {
                case "tinroof": rain = Math.Max(rain, amount); break;
                case "whiteout":
                    snow = Math.Max(snow, SnowIntensity(ambience.ColonyMapId, id, amount));
                    break;
                case "cinders": ash = Math.Max(ash, amount); break;
                case "dunes": sand = Math.Max(sand, amount); break;
            }
        }

        var elapsed = _ticker.RoundDuration();
        var time = (float) elapsed.TotalSeconds;
        var solar = CMUColonyClock.SolarTime(elapsed);
        var sun = ambience.DayCycle ? Math.Max(0, MathF.Sin((solar - .25f) * MathF.Tau)) : 0f;
        var night = ambience.DayCycle ? 1 - CMUColonySoundscape.DayWeight(solar, true) : 0f;
        var dawn = ambience.DayCycle ? Math.Max(0, 1 - MathF.Abs(solar - .25f) / .082f) : 0f;
        // A rocky mesa is not a permanent sandstorm. Only loose dunes drift in dry gusts.
        if (profile?.Bed == "dunes" && storm == 0)
            sand = .15f * Math.Max(0, MathF.Sin(time * .093f) - .25f) * (1 - night);
        var (wind, drift) = Flow(time, storm);
        return _lastSample = new Sky(true, time, sun, night, dawn, storm, rain, snow, ash, sand,
            profile?.Environment == ColonyEnvironment.Wild, profile?.Environment == ColonyEnvironment.City, wind, drift);
    }
}
