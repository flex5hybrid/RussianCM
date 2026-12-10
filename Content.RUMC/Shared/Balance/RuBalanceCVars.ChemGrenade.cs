using Robust.Shared.Configuration;

namespace Content.Shared._RuCM.Balance;

public sealed partial class RuBalanceCVars
{
    public static readonly CVarDef<int> ChemGrenadeFireMaxRadius =
        CVarDef.Create("rucm.chem_grenade.fire_max_radius", 3, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<int> ChemGrenadeFireMaxIntensity =
        CVarDef.Create("rucm.chem_grenade.fire_max_intensity", 25, CVar.SERVER | CVar.REPLICATED);

    public static readonly CVarDef<int> ChemGrenadeFireMaxDuration =
        CVarDef.Create("rucm.chem_grenade.fire_max_duration", 20, CVar.SERVER | CVar.REPLICATED);

    /// <summary>Units at which grenade fire reaches its max radius.</summary>
    public static readonly CVarDef<int> ChemGrenadeFireFullVolume =
        CVarDef.Create("rucm.chem_grenade.fire_full_volume", 300, CVar.SERVER | CVar.REPLICATED);
}
