using Robust.Shared;
using Robust.Shared.Configuration;

namespace Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;

[CVarDefs]
public sealed partial class CMUWalkerCVars : CVars
{
    public static readonly CVarDef<int> MaxWalkersPerHive =
        CVarDef.Create("cmu.max_walkers_per_hive", 8, CVar.SERVERONLY);
}

[ByRefEvent]
public record struct CMUWalkerCapacityEvent(EntityUid Injector, bool Full = false);
