using Robust.Shared.Configuration;

namespace Content.Shared._RMC14.Weather;

[CVarDefs]
public sealed class WinterCVars
{
    // Set before map initialization. A round restart rebuilds the original map cycles.
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("rucm.winter", true, CVar.SERVER | CVar.REPLICATED);

    // RuCM changes — CFB-04: let operators test traversability without changing seasonal visuals.
    public static readonly CVarDef<bool> SnowTraversal =
        CVarDef.Create("rucm.snow_traversal", false, CVar.SERVER | CVar.REPLICATED);
}
