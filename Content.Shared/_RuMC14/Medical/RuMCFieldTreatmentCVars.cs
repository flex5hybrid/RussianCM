using Robust.Shared.Configuration;

namespace Content.Shared._RuMC14.Medical;

[CVarDefs]
public sealed class RuMCFieldTreatmentCVars
{
    public static readonly CVarDef<float> WalkingMultiplier =
        CVarDef.Create("rucm.field_treatment_walk_multiplier", 1.5f, CVar.SERVER | CVar.REPLICATED);
}
