using Robust.Shared.Configuration;

namespace Content.Shared._RMC14.Weather;

[CVarDefs]
public sealed class WinterCVars
{
    // Set before map initialization. A round restart rebuilds the original map cycles.
    public static readonly CVarDef<bool> Enabled =
        CVarDef.Create("rucm.winter", true, CVar.SERVER | CVar.REPLICATED);
}
