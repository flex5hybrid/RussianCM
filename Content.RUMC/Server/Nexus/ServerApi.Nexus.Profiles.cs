using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared.Administration;
using Content.Shared.Mind;
using Content.Shared.Players.PlayTimeTracking;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    internal static long? NexusOverallSeconds(IEnumerable<PlayTime> playtimes)
    {
        var overall = playtimes.FirstOrDefault(entry => entry.Tracker == PlayTimeTrackingShared.TrackerOverall.Id);
        return (long?) overall?.TimeSpent.TotalSeconds;
    }

    internal async Task<(int Total, object[] Entries)> NexusTrackerPageAsync(IEnumerable<PlayTime> playtimes, int offset, bool staff)
    {
        var sorted = playtimes.OrderByDescending(entry => entry.TimeSpent)
            .ThenBy(entry => entry.Tracker, StringComparer.Ordinal).ToArray();
        if (sorted.Length == 0)
            return (0, []);

        return await RunOnMainThread(() =>
        {
            var visible = staff ? sorted : sorted.Where(entry =>
                !_prototypeManager.TryIndex<PlayTimeTrackerPrototype>(entry.Tracker, out var tracker) || tracker.ShowInStatsMenu).ToArray();
            var page = visible.Skip(offset).Take(NexusPageSize).ToArray();
            var names = NexusTrackerNames(page.Select(entry => entry.Tracker));
            object[] entries = page.Select(entry => new
            {
                id = entry.Tracker, name = names.GetValueOrDefault(entry.Tracker), seconds = (long) entry.TimeSpent.TotalSeconds,
            }).ToArray();
            return (visible.Length, entries);
        });
    }

    private Dictionary<string, string> NexusTrackerNames(IEnumerable<string> trackers)
    {
        var names = new Dictionary<string, string>();
        var missing = new HashSet<string>();
        foreach (var id in trackers)
        {
            if (id == PlayTimeTrackingShared.TrackerOverall.Id ||
                !_prototypeManager.TryIndex<PlayTimeTrackerPrototype>(id, out var tracker) || !tracker.ShowInStatsMenu)
                continue;

            if (tracker.Name is {} key && _loc.TryGetString(key, out var name))
                names[id] = name;
            else
                missing.Add(id);
        }

        if (missing.Count == 0)
            return names;

        // Prefer the same base job as the in-game statistics for shared trackers.
        foreach (var job in _prototypeManager.EnumeratePrototypes<JobPrototype>()
                     .Where(job => !job.Abstract && !job.Hidden && missing.Contains(job.PlayTimeTracker.Id))
                     .OrderByDescending(job => job.BasePlaytimeTracker)
                     .ThenByDescending(job => job.ID == job.PlayTimeTracker.Id)
                     .ThenBy(job => job.ID, StringComparer.Ordinal))
        {
            if (missing.Remove(job.PlayTimeTracker.Id))
                names[job.PlayTimeTracker.Id] = KabanJobCatalog.DisplayName(job);
        }

        return names;
    }

    private static bool NexusTimeRequirement(JobRequirement requirement)
        => requirement is RoleTimeRequirement or DepartmentTimeRequirement or OverallPlaytimeRequirement;

    internal object NexusRolePage(int offset, bool staff = false, string? search = null)
    {
        var roles = _entityManager.System<SharedRoleSystem>();
        var available = KabanJobCatalog.Jobs(_prototypeManager)
            .Where(job => !job.Abstract && (staff || roles.GetRoleRequirements(job)?.Any(NexusTimeRequirement) == true))
            .Select(job => new { id = job.ID, name = KabanJobCatalog.DisplayName(job), whitelisted = job.Whitelisted })
            .Where(job => string.IsNullOrEmpty(search) || job.id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                          job.name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(job => job.name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(job => job.id, StringComparer.Ordinal).ToArray();
        return new { total = available.Length, roles = available.Skip(offset).Take(NexusPageSize) };
    }

    private async Task NexusStaffProfileAsync(IStatusHandlerContext context, NexusIdentity actor, Guid player,
        int offset, CancellationToken cancel)
    {
        var user = new NetUserId(player);
        var account = await _db.GetPlayerRecordByUserId(user, cancel);
        if (account == null)
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return;
        }

        var accountLink = await _db.GetNexusIdentityByPlayer(player, cancel);
        var preferences = await _db.GetPlayerPreferencesAsync(user, cancel);
        var playtime = await _db.GetPlayTimes(player, cancel);
        var timers = await NexusTrackerPageAsync(playtime, offset, staff: true);
        var rounds = await _db.GetNexusRoundHistory(player, offset, NexusPageSize + 1, cancel);
        if (await NexusStaffAsync(actor, AdminFlags.ViewNotes, cancel) is not {} staff)
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        var canModerate = await NexusModerationMenuAsync(staff, user, cancel);
        var online = await RunOnMainThread(() => NexusLiveProfile(staff, user));
        AuditNexus(actor, "profile.staff", player.ToString());
        await context.RespondJsonAsync(new
        {
            account = account.LastSeenUserName, player, lastSeen = account.LastSeenTime,
            discord = accountLink?.DiscordId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            online = online.Online, currentCharacter = online.Character, currentRole = online.Role, canModerate,
            characters = preferences?.Profiles.OrderBy(profile => profile.Slot).Select(profile => new
            {
                name = profile.CharacterName, profile.Species, profile.Age, profile.FlavorText, profile.FullDescription,
                profile.HairName, profile.HairColor, profile.EyeColor, profile.SkinColor,
            }),
            trackers = timers.Entries,
            totalTrackers = timers.Total,
            overallSeconds = NexusOverallSeconds(playtime),
            rounds = rounds.Take(NexusPageSize),
            hasMoreRounds = rounds.Count > NexusPageSize,
        });
    }

    internal (bool Online, string? Character, string? Role) NexusLiveProfile(NexusStaffAccess staff, NetUserId user)
    {
        var online = _playerManager.TryGetSessionById(user, out var session);
        if (!online || session?.AttachedEntity == null || !staff.Data.HasFlag(AdminFlags.ViewNotes | AdminFlags.PlayerList) ||
            !_entityManager.System<SharedMindSystem>().TryGetMind(user, out var mindId, out var mind) ||
            mind.OwnedEntity != session.AttachedEntity ||
            !_entityManager.System<SharedJobSystem>().MindTryGetJob(mindId, out var job) || job.Hidden || job.Abstract ||
            !job.SetPreference)
            return (online, null, null);

        return (true, mind.CharacterName, KabanJobCatalog.DisplayName(job));
    }

    private async Task NexusProgressAsync(IStatusHandlerContext context, NexusIdentity actor, string? role, CancellationToken cancel)
    {
        if (role is not { Length: > 0 and <= 120 })
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        var times = (await _db.GetPlayTimes(actor.PlayerId, cancel)).ToDictionary(entry => entry.Tracker, entry => entry.TimeSpent);
        var progress = await RunOnMainThread(() => NexusRoleProgress(role, times));

        if (progress == null)
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
        else
            await context.RespondJsonAsync(progress);
    }

    internal object? NexusRoleProgress(string role, IReadOnlyDictionary<string, TimeSpan> times)
    {
        if (!_prototypeManager.TryIndex<JobPrototype>(role, out var job) || job.Abstract || job.Hidden)
            return null;

        var requirements = _entityManager.System<SharedRoleSystem>().GetRoleRequirements(job);
        var names = NexusTrackerNames(requirements?.OfType<RoleTimeRequirement>().Select(item => item.Role.Id) ?? []);
        var relevant = requirements?.Where(NexusTimeRequirement)
            .Select(requirement =>
            {
                var met = requirement.Check(_entityManager, _prototypeManager, null, times, out var explanation);
                var (name, time) = requirement switch
                {
                    RoleTimeRequirement timer => (names.GetValueOrDefault(timer.Role.Id), timer.Time),
                    DepartmentTimeRequirement department =>
                        (_loc.GetString(_prototypeManager.Index(department.Department).Name), department.Time),
                    OverallPlaytimeRequirement overall => (null, overall.Time),
                    _ => throw new InvalidOperationException(),
                };
                return new
                {
                    met, text = explanation?.ToString(), name, requiredSeconds = (long) time.TotalSeconds,
                    inverted = requirement.Inverted,
                };
            }).ToArray();
        return new { role = KabanJobCatalog.DisplayName(job), whitelisted = job.Whitelisted, requirements = relevant };
    }

    private async Task NexusPublicProfileAsync(IStatusHandlerContext context, string? name, CancellationToken cancel)
    {
        var approved = Environment.GetEnvironmentVariable("RUCM_NEXUS_PUBLIC_PROFILE_IDS");
        if (name is not { Length: > 0 and <= 64 } || string.IsNullOrWhiteSpace(approved))
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return;
        }

        var account = await _db.GetPlayerRecordByUserName(name, cancel);
        if (account == null || !approved.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Any(entry => Guid.TryParse(entry, out var id) && id == account.UserId.UserId))
        {
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
            return;
        }

        var trackers = await _db.GetPlayTimes(account.UserId.UserId, cancel);
        await context.RespondJsonAsync(new { account = account.LastSeenUserName,
            playtimeSeconds = NexusOverallSeconds(trackers) });
    }
}
