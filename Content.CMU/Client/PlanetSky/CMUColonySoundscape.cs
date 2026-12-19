using Content.Shared.CMU14.PlanetSky;

namespace Content.Client.CMU14.PlanetSky;

internal enum ColonyEnvironment : byte
{
    Remote,
    City,
    Wild,
    Sealed,
    Underground,
}

/// <summary>
/// Indexed by RMCPlanetMapPrototype.MapId, including legacy and distress variants.
/// Bed persists through the entire cycle. On fixed-sky maps only workload and background activity change.
/// </summary>
internal sealed record CMUColonySoundscape(
    string Bed, string Day, string Night, string Detail, string Alternate, ColonyEnvironment Environment)
{
    internal static readonly IReadOnlyDictionary<string, CMUColonySoundscape> Profiles =
        new Dictionary<string, CMUColonySoundscape>(StringComparer.OrdinalIgnoreCase)
        {
            ["banerjeescanal"] = new("viaduct", "traffic", "rapids", "flyover", "foghorn", ColonyEnvironment.City),
            ["CMULV376BarkersLament"] = new("leaves", "borer", "crickets", "rockfall", "howler", ColonyEnvironment.Wild),
            ["BosenmoriBasho"] = new("mesa", "pistons", "dunes", "rockfall", "Ship/purge", ColonyEnvironment.Remote),
            ["auchances"] = new("borer", "kilns", "karst", "rockfall", "Ship/gantry", ColonyEnvironment.Remote),
            ["CMUCharonsCrucible"] = new("caldera", "kilns", "pistons", "rockfall", "Ship/purge", ColonyEnvironment.Remote),
            ["aucorsat"] = new("habitat", "Ship/mainframe", "Ship/cryo", "Ship/relay", "Ship/purge", ColonyEnvironment.Sealed),
            ["aufiorina"] = new("liftshaft", "Ship/bay", "Ship/ducts", "Ship/bulkhead", "Ship/strain", ColonyEnvironment.Sealed),
            ["Flight"] = new("liftshaft", "traffic", "viaduct", "flyover", "Ship/gantry", ColonyEnvironment.City),
            ["cmufortmcneil"] = new("mesa", "borer", "habitat", "Ship/spool", "rockfall", ColonyEnvironment.Remote),
            ["hopesretreat"] = new("dunes", "pistons", "mesa", "rockfall", "Ship/bleed", ColonyEnvironment.Remote),
            ["hybrisaprospera"] = new("viaduct", "traffic", "habitat", "flyover", "Ship/gantry", ColonyEnvironment.City),
            ["auKutjevo"] = new("mesa", "habitat", "pistons", "Ship/purge", "Ship/relay", ColonyEnvironment.Remote),
            ["GixensCaverns"] = new("karst", "pistons", "rapids", "drips", "rockfall", ColonyEnvironment.Underground),
            ["hybrisametro"] = new("habitat", "viaduct", "liftshaft", "Ship/gantry", "flyover", ColonyEnvironment.City),
            ["LV624"] = new("canopy", "woodland", "marsh", "howler", "diver", ColonyEnvironment.Wild),
            ["AU747"] = new("dunes", "borer", "karst", "rockfall", "Ship/strain", ColonyEnvironment.Remote),
            ["stablegarrison"] = new("habitat", "traffic", "crickets", "flyover", "Ship/spool", ColonyEnvironment.City),
            ["CMULV624"] = new("canopy", "pistons", "leaves", "howler", "drips", ColonyEnvironment.Wild),
            ["portneroid"] = new("breakers", "viaduct", "pistons", "foghorn", "Ship/gantry", ColonyEnvironment.Wild),
            ["Sheperds"] = new("leaves", "woodland", "crickets", "diver", "howler", ColonyEnvironment.Wild),
            ["auShivas"] = new("permafrost", "borer", "whiteout", "iceshift", "rockfall", ColonyEnvironment.Remote),
            ["SolarisRidge"] = new("mesa", "dunes", "karst", "rockfall", "Ship/strain", ColonyEnvironment.Remote),
            ["au14sorokyne"] = new("leaves", "kilns", "marsh", "drips", "Ship/bleed", ColonyEnvironment.Wild),
            ["StableGarrisonRedux"] = new("mesa", "traffic", "habitat", "flyover", "Ship/gantry", ColonyEnvironment.City),
            ["StableGarrisonReduxDistress"] = new("mesa", "liftshaft", "karst", "Ship/strain", "rockfall", ColonyEnvironment.Remote),
            ["AUTrijentMap"] = new("spillway", "pistons", "habitat", "Ship/spool", "Ship/bleed", ColonyEnvironment.Remote),
            ["CMUVaradero"] = new("breakers", "leaves", "canopy", "diver", "foghorn", ColonyEnvironment.Wild),
        };

    // Apply after deduplication to silence wildlife from both the planet profile and the local biome.
    internal static float Response(string layer, bool powered, float wildlife, float speed) => layer switch
    {
        "woodland" or "marsh" or "crickets" or "diver" or "howler" => wildlife,
        "wind" or "leaves" or "canopy" or "dunes" or "whiteout" or "cinders" =>
            0.72f + Math.Clamp(speed, 0, 1.5f) * 0.43f,
        "Ship/strain" or "Ship/bulkhead" => 1,
        "engine" or "pistons" or "borer" or "kilns" or "liftshaft" or "habitat" => powered ? 1 : 0,
        _ when layer.StartsWith("Ship/", StringComparison.Ordinal) => powered ? 1 : 0,
        _ => 1,
    };

    internal static string Path(string name) => "/Audio/CMU14/" + (name switch
    {
        "woodland" or "traffic" => "Colony/" + name,
        _ when name.StartsWith("Ship/", StringComparison.Ordinal) => name,
        _ => "Colony/Soundscapes/" + name,
    }) + ".ogg";

    // Fade over dawn and dusk. Colonies with fixed lighting follow the morning and night shift bells.
    internal static float DayWeight(float solar, bool dayCycle)
    {
        var dusk = dayCycle ? 0.77f : 0.2f + 2f / 3f;
        return Math.Clamp(MathF.Min(solar - 0.2f, dusk - solar) / 0.08f + 0.5f, 0, 1);
    }

    internal static string? AreaLayer(string id)
    {
        bool Has(string text) => id.Contains(text, StringComparison.OrdinalIgnoreCase);

        if (Has("Cave") || Has("Tunnel") || Has("Underground") || Has("Mineshaft") || Has("Basement") ||
            Has("Sewer") || Has("Catacomb") || Has("Subterranean") || Has("Cavern") || Has("Undercroft"))
            return "karst";
        if (Has("Medbay") || Has("Medical") || Has("Hospital") || Has("Morgue") || Has("Cryo"))
            return "Ship/coolant";
        if (Has("Generator") || Has("Power") || Has("Reactor") || Has("EngineRoom") || Has("EngineEast") ||
            Has("EngineWest") || Has("Electrical") || Has("Engineering") ||
            Has("Processor") || Has("Smes") || Has("Filtration") || Has("Pump"))
            return "pistons";
        if (Has("Comms") || Has("Research") || Has("Lab") || Has("Server") || Has("Control"))
            return "Ship/mainframe";
        if (Has("WaterTreatment") || Has("Floodgate") || Has("DamInterior"))
            return "spillway";
        if (Has("Mining") || Has("DrillSite") || Has("Excavation"))
            return "borer";
        if (Has("Garage") || Has("Cargo") || Has("Hangar") || Has("Workshop") || Has("MotorPool"))
            return "Ship/bay";
        if (Has("Beach") || Has("Ocean") || Has("Coast") || Has("Pontoon"))
            return "breakers";
        if (Has("River") || Has("Marsh") || Has("Waterfall") || Has("TheCanal") || Has("Reservoir"))
            return "rapids";
        if (Has("Jungle") || Has("Preserve") || Has("Forest") || Has("Biodome") || Has("Greenhouse") || Has("Botany"))
            return "leaves";
        if (Has("Street") || Has("Road") || Has("Avenue"))
            return "traffic";
        // DesertDam is the common map prefix, including the hospital and dam offices.
        if (id.EndsWith("Desert", StringComparison.OrdinalIgnoreCase) || Has("Barrens"))
            return "dunes";
        return null;
    }

    // Match specific phenomena before generic "storm". Strata storms use the Rain collection.
    internal static string? WeatherLayer(string id, bool covered)
    {
        bool Has(string text) => id.Contains(text, StringComparison.OrdinalIgnoreCase);
        if (CMUClimate.IsSnow(id))
            return "whiteout";
        if (Has("Hail"))
            return "sleet";
        if (Has("Ash") || Has("Dust") || Has("Fallout"))
            return "cinders";
        if (Has("Sand"))
            return "dunes";
        if (Has("Spore"))
            return "mist";
        if (Has("Rain") || Has("Storm"))
            return covered ? "tinroof" : "mist";
        return null;
    }

    internal static float Severity(string id)
    {
        if (id.EndsWith("VeryLight", StringComparison.OrdinalIgnoreCase))
            return 0.26f;
        if (id.EndsWith("Light", StringComparison.OrdinalIgnoreCase))
            return 0.48f;
        if (id.EndsWith("Medium", StringComparison.OrdinalIgnoreCase))
            return 0.72f;
        return 1f;
    }
}
