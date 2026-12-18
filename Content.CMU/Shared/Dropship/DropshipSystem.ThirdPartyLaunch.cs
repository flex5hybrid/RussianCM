using Content.Shared.CMU14.Round;
using Content.Shared.CMU14.Dropship;

namespace Content.Shared._RMC14.Dropship;

public abstract partial class SharedDropshipSystem
{
    // third parties (round-start survivor dropships and co) skip the fueling lockout. it only
    // holds govfor/opfor back while the round sets up, third parties should already be planetside
    /// <summary>The console's own fuelling time (<see cref="CMUDropshipLaunchDelayComponent"/>), else the server's.</summary>
    private TimeSpan GetInitialDelay(EntityUid computer)
    {
        return TryComp<CMUDropshipLaunchDelayComponent>(computer, out var delay) ? delay.Delay : _dropshipInitialDelay;
    }

    private bool IsExemptFromInitialDelay(EntityUid computer)
    {
        return TryComp<WhitelistedShuttleComponent>(computer, out var whitelist) &&
               string.Equals(whitelist.Faction, "thirdparty", StringComparison.OrdinalIgnoreCase);
    }
}
