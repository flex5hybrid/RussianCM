using System.IO;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Players.PlayTimeTracking;
using Content.Shared._RuCM.Kaban;
using Content.Shared.CCVar;
using Content.Shared.Players.PlayTimeTracking;
using Content.Shared.Roles;
using Robust.Server.ServerStatus;
using Robust.Shared.ContentPack;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [Dependency] private IResourceManager _portalResources = default!;

    private async Task NexusActivityAsync(IStatusHandlerContext context, Guid player, string? days, CancellationToken cancel)
    {
        if (days is not (null or "7" or "30"))
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        var length = days == "30" ? 30 : 7;
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(3));
        var start = today.AddDays(1 - length * 2);
        var startUtc = start.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddHours(-3);
        var rounds = await _db.NexusRoundStarts(player, startUtc, cancel);
        var totals = _portalResources.UserData.RootDir is { } root
            ? await PlayTimeTrackingManager.ReadNexusTime(Path.Combine(root, "Nexus", "Activity"), player,
                start.DayNumber, today.DayNumber, cancel)
            : new Dictionary<int, long>();
        var timers = await _db.GetPlayTimes(player, cancel);
        var favorites = await RunOnMainThread(() =>
        {
            var visible = KabanJobCatalog.Jobs(_prototypeManager).Select(j => j.PlayTimeTracker.Id).ToHashSet();
            var top = timers.Where(t => t.TimeSpent > TimeSpan.Zero && visible.Contains(t.Tracker) &&
                _prototypeManager.TryIndex<PlayTimeTrackerPrototype>(t.Tracker, out var prototype) && prototype.ShowInStatsMenu)
                .OrderByDescending(t => t.TimeSpent).ThenBy(t => t.Tracker, StringComparer.Ordinal).Take(3).ToArray();
            var names = NexusTrackerNames(top.Select(t => t.Tracker));
            return top.Select(t => new { id = t.Tracker, name = names.GetValueOrDefault(t.Tracker),
                seconds = (long) t.TimeSpent.TotalSeconds }).ToArray();
        });
        await context.RespondJsonAsync(new
        {
            days = length, overallSeconds = NexusOverallSeconds(timers), favorites,
            timeline = NexusTimeline(start, length * 2, rounds, totals),
        });
    }

    internal static object[] NexusTimeline(DateOnly first, int count, List<DateTime> rounds, Dictionary<int, long> totals)
    {
        var byDate = rounds.GroupBy(t => DateOnly.FromDateTime(t.AddHours(3))).ToDictionary(g => g.Key, g => g.Count());
        return Enumerable.Range(0, count).Select(i =>
        {
            var date = first.AddDays(i);
            return new { date, rounds = byDate.GetValueOrDefault(date),
                seconds = totals.TryGetValue(date.DayNumber, out var time) ? (long?) time : null };
        }).ToArray();
    }

    private async Task NexusCareerAsync(IStatusHandlerContext context, Guid player, CancellationToken cancel)
    {
        var times = (await _db.GetPlayTimes(player, cancel)).ToDictionary(t => t.Tracker, t => t.TimeSpent);
        var grants = (await _db.GetJobWhitelists(player, cancel)).ToHashSet(StringComparer.Ordinal);
        await context.RespondJsonAsync(await RunOnMainThread(() => NexusCareer(times, grants)));
    }

    internal object NexusCareer(IReadOnlyDictionary<string, TimeSpan> times, IReadOnlySet<string> grants)
    {
        var roles = _entityManager.System<SharedRoleSystem>();
        var timersEnabled = _config.GetCVar(CCVars.GameRoleTimers);
        var candidates = new List<CareerRole>();
        foreach (var job in KabanJobCatalog.Jobs(_prototypeManager).Where(j => !j.Abstract))
        {
            var needs = roles.GetRoleRequirements(job)?.Where(NexusTimeRequirement).ToArray() ?? [];
            if (needs.Length == 0 && !job.Whitelisted)
                continue;

            double progress = 0;
            var met = 0;
            long longest = 0;
            var unavailable = false;
            foreach (var req in needs)
            {
                var elapsed = NexusCurrentSeconds(req, times);
                var required = (long) NexusRequiredTime(req).TotalSeconds;
                if (!timersEnabled || req.Check(_entityManager, _prototypeManager, null, times, out _))
                {
                    met++;
                    progress++;
                }
                else if (req.Inverted)
                    unavailable = true;
                else
                {
                    progress += Math.Clamp(elapsed / (double) Math.Max(required, 1), 0, 1);
                    longest = Math.Max(longest, required - elapsed);
                }
            }
            if (unavailable)
                continue;
            var access = NexusHasRoleAccess(job, grants, times);
            var percent = met == needs.Length ? 100 : Math.Min(99, (int) (100 * progress / needs.Length));
            candidates.Add(new CareerRole(job.ID, KabanJobCatalog.DisplayName(job), access, percent, longest,
                (long) times.GetValueOrDefault(job.PlayTimeTracker.Id).TotalSeconds));
        }
        // Different requirements can advance simultaneously. Never promise the sum as an ETA.
        var ready = candidates.Where(item => item.Percent == 100 && item.Access)
            .OrderBy(item => item.Played).ThenBy(item => item.Name).ToArray();
        var next = candidates.Where(item => item.Percent < 100)
            .OrderByDescending(item => item.Percent).ThenBy(item => item.Longest).ThenByDescending(item => item.Access)
            .ThenBy(item => item.Name).ToArray();
        var review = candidates.Where(item => item.Percent == 100 && !item.Access).OrderBy(item => item.Name).ToArray();
        return new { timersEnabled, ready = ready.Take(3), next = next.Take(3), review = review.Take(2),
            readyCount = ready.Length, pendingCount = next.Length, reviewCount = review.Length };
    }

    internal sealed record CareerRole(string Id, string Name, bool Access, int Percent, long Longest, long Played);
}
