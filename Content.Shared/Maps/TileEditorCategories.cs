using Robust.Shared.Localization;
using Robust.Shared.Utility;

namespace Content.Shared.Maps;

/// <summary>
/// CMU: files tiles in the tile spawn menu under where they come from, read off their sprite folder,
/// e.g. <c>/Textures/_RMC14/Tiles/hybrisa/</c> gives "Origin: RMC-14" and "Map: Hybrisa Prospecting".
/// </summary>
public static class TileEditorCategories
{
    // Texture root folder -> origin.
    private static readonly Dictionary<string, string> Origins = new(StringComparer.OrdinalIgnoreCase)
    {
        ["_RMC14"] = "tile-category-origin-rmc",
        ["CMU14"] = "tile-category-origin-cmu",
        ["_CMU14"] = "tile-category-origin-cmu",
        ["AU14"] = "tile-category-origin-cmu",
        ["_CM13"] = "tile-category-origin-cm13",
        ["_RuMC"] = "tile-category-origin-rumc",
        ["_RuMC14"] = "tile-category-origin-rumc",
        ["_SS14"] = "tile-category-origin-ss14",
        ["Tiles"] = "tile-category-origin-ss14",
    };

    // Any folder in the sprite path -> the map or set the art belongs to.
    private static readonly Dictionary<string, string> Sets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["almayer"] = "tile-category-ship-almayer",
        ["warship"] = "tile-category-ship-warship",
        ["Medbay_Tiles"] = "tile-category-ship-warship",
        ["shuttle"] = "tile-category-set-shuttles",
        ["escape_pods"] = "tile-category-set-shuttles",
        ["Dropships"] = "tile-category-set-dropships",
        ["supply_drop"] = "tile-category-set-shuttles",
        ["corsat"] = "tile-category-map-corsat",
        ["hybrisa"] = "tile-category-map-hybrisa",
        ["kutjevo"] = "tile-category-map-kutjevo",
        ["prison"] = "tile-category-map-fiorina",
        ["sheperd"] = "tile-category-map-shepherd",
        ["strata"] = "tile-category-map-strata",
        ["auto_strata_grass"] = "tile-category-map-strata",
        ["sorokyne"] = "tile-category-map-strata",
        ["shiva"] = "tile-category-map-shiva",
        ["bigred"] = "tile-category-map-solaris",
        ["red_desert"] = "tile-category-map-solaris",
        ["varadero"] = "tile-category-map-varadero",
        ["auto_tyrargo_grass"] = "tile-category-map-tyrargo",
        ["Bosenmori"] = "tile-category-map-bosenmori",
        ["CharonsCrucible"] = "tile-category-map-charons-crucible",
        ["Yautja"] = "tile-category-set-yautja",
        ["Arena"] = "tile-category-set-arena",
        ["multizgrates"] = "tile-category-set-multiz",
        ["Roofs"] = "tile-category-set-roofs",
        ["midway_roof"] = "tile-category-set-roofs",
        ["Lava"] = "tile-category-set-lava",
        ["Engineer"] = "tile-category-set-engineer",
        ["auto_ice"] = "tile-category-set-snow",
        ["snow2"] = "tile-category-set-snow",
        ["snow2b"] = "tile-category-set-snow",
        ["asphalt"] = "tile-category-set-roads",
        ["browndirt_road"] = "tile-category-set-roads",
        ["planet"] = "tile-category-set-planet",
    };

    public static List<string> Build(ContentTileDefinition def)
    {
        var keys = new List<string>();
        foreach (var extra in def.ExtraEditorCategories)
        {
            if (!keys.Contains(extra))
                keys.Add(extra);
        }

        if (def.Sprite is { } sprite)
        {
            var segments = sprite.ToString().Split('/', StringSplitOptions.RemoveEmptyEntries);
            // segments[0] is "Textures"; the file itself is last
            if (segments.Length > 1 && Origins.TryGetValue(segments[1], out var origin) && !keys.Contains(origin))
                keys.Add(origin);

            for (var i = 1; i < segments.Length - 1; i++)
            {
                if (Sets.TryGetValue(segments[i], out var set) && !keys.Contains(set))
                    keys.Add(set);
            }
        }

        var loc = IoCManager.Resolve<ILocalizationManager>();
        var names = new List<string>(keys.Count);
        foreach (var key in keys)
        {
            names.Add(loc.TryGetString(key, out var name) ? name : key);
        }

        return names;
    }
}
