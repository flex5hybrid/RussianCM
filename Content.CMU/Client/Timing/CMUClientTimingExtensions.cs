// Ported from RMC-14 (https://github.com/RMC-14/RMC-14/pull/11402), itself a port of funky-station/forky-station#67. MIT.
using Robust.Client.Timing;

namespace Content.Client.CMU14.Timing;

public static class CMUClientTimingExtensions
{
    public static TimeSpan LastRealTime(this IClientGameTiming timing)
    {
        var predictedTicks = Math.Max(0, (int) (timing.CurTick.Value - timing.LastRealTick.Value));
        return timing.CurTime - timing.TickPeriod * predictedTicks;
    }
}
