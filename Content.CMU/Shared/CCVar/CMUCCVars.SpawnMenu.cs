using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>
    /// Entity prototype IDs favourited in the entity spawn menu, separated by semicolons.
    /// </summary>
    public static readonly CVarDef<string> CMUSpawnMenuFavourites =
        CVarDef.Create("cmu.spawn_menu.entity_favourites", string.Empty, CVar.ARCHIVE | CVar.CLIENTONLY);
}
