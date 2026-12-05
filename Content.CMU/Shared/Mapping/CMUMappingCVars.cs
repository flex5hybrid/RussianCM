using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Shared.CMU14.Mapping;

/// <summary>Client-side preferences for the decal placer (the entity spawn window keeps its own in the engine CVars).</summary>
[CVarDefs]
public sealed partial class CMUMappingCVars : CVars
{
    /// <summary>Favourite decal prototype IDs, separated by ';'.</summary>
    public static readonly CVarDef<string> DecalFavourites =
        CVarDef.Create("cmu.mapping.decal_favourites", string.Empty, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>Pixel size of a decal tile in the decal placer.</summary>
    public static readonly CVarDef<int> DecalTileSize =
        CVarDef.Create("cmu.mapping.decal_tile_size", 48, CVar.CLIENTONLY | CVar.ARCHIVE);
}
