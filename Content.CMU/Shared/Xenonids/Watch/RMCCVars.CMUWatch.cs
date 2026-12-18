using Robust.Shared.Configuration;

namespace Content.Shared._RMC14.CCVar;

public sealed partial class RMCCVars
{
    /// <summary>
    /// How often the CMU watch window refreshes its xeno list.
    /// </summary>
    public static readonly CVarDef<float> CMUXenoWatchUpdateEverySeconds =
        CVarDef.Create("cmu.xeno_watch_update_every_seconds", 0.5f, CVar.REPLICATED | CVar.SERVER);
}
