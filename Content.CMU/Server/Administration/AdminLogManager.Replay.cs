using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using static Content.Shared.Administration.Logs.CMUIncidentReplay;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogManager
{
    internal sealed record ReplaySlice(long Center, long First, long Last, DateTime At, SharedAdminLog[] Logs, bool Limited);
    private const int ReplayQueryLimit = 1024;

    internal static ReplaySlice ReplayRange(DateTime eventTime, long offset, DateTime first, DateTime last)
    {
        var lower = Math.Min(0, (long) Math.Floor((first - eventTime).TotalMilliseconds));
        var upper = Math.Max(0, (long) Math.Ceiling((last - eventTime).TotalMilliseconds));
        var center = Math.Clamp(offset, lower, upper);
        return new(center, lower, upper, eventTime.AddMilliseconds(center), [], false);
    }

    internal async Task<ReplaySlice> CMUReplayLogs(int round, DateTime eventTime, long offset, bool live,
        CancellationToken token)
    {
        // Stay on the simulation thread while accessing the round dictionary. Copy just this interval
        // instead of scanning and reversing the whole round for every playback request.
        if (_roundsLogCache.TryGetValue(round, out var cache))
        {
            lock (cache)
            {
                if (cache.Count > 0)
                {
                    var range = ReplayRange(eventTime, offset, cache[0].Date, live ? DateTime.UtcNow : cache[^1].Date);
                    int LowerBound(DateTime instant)
                    {
                        var low = 0;
                        var high = cache.Count;
                        while (low < high)
                        {
                            var mid = low + (high - low) / 2;
                            if (cache[mid].Date < instant)
                                low = mid + 1;
                            else
                                high = mid;
                        }
                        return low;
                    }

                    var from = LowerBound(range.At.AddMilliseconds(-RadiusMs));
                    var until = LowerBound(range.At.AddMilliseconds(RadiusMs).AddTicks(1));
                    var count = Math.Clamp(until - from, 0, ReplayQueryLimit * 2);
                    if (until - from > count)
                        from = Math.Clamp(LowerBound(range.At) - count / 2, from, until - count);
                    var logs = new SharedAdminLog[count];
                    cache.CopyTo(from, logs, 0, count);
                    return range with { Logs = logs, Limited = until - from > count || count == ReplayQueryLimit * 2 };
                }
            }
        }

        Task<List<SharedAdminLog>> Read(DateOrder order, int limit, DateTime? before = null, DateTime? after = null) =>
            All(new LogFilter
            {
                Round = round, IncludeNonPlayers = true, DateOrder = order, Limit = limit,
                Before = before, After = after, CancellationToken = token,
            });

        var first = await Read(DateOrder.Ascending, 1);
        var last = await Read(DateOrder.Descending, 1);
        var page = ReplayRange(eventTime, offset, first.Count == 0 ? eventTime : first[0].Date,
            live ? DateTime.UtcNow : last.Count == 0 ? eventTime : last[0].Date);
        token.ThrowIfCancellationRequested();
        var left = await Read(DateOrder.Descending, ReplayQueryLimit, page.At, page.At.AddMilliseconds(-RadiusMs).AddTicks(-1));
        var right = await Read(DateOrder.Ascending, ReplayQueryLimit, page.At.AddMilliseconds(RadiusMs).AddTicks(1), page.At.AddTicks(-1));
        return page with
        {
            Logs = left.Concat(right).ToArray(),
            Limited = left.Count == ReplayQueryLimit || right.Count == ReplayQueryLimit,
        };
    }
}
