using Robust.Shared.GameStates;

namespace Content.Shared.CMU14.PlanetSky;

/// <summary>Map climate is explicit. A cold ambient track or a few snow tiles do not define a planet.</summary>
public static class CMUClimate
{
    public static bool AllowsSnow(string? mapId) =>
        string.Equals(mapId, "auShivas", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(mapId, "tartarusprison", StringComparison.OrdinalIgnoreCase);

    // The Strata "clear sky" sprite is light snow. StrataStorm instead renders rain.
    public static bool IsSnow(string id) => id is "WeatherSnowfallLight" or "WeatherSnowfallMedium" or
        "WeatherSnowfallHeavy" or "CMUWeatherNitrogenCold" or "RMCStrataClearsky" or
        "RMCStrataSnowing" or "RMCStrataBlizzard";
}

/// <summary>Tags a snow planet before its ambient profile is available, including legacy game maps.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class CMUSnowClimateComponent : Component;
