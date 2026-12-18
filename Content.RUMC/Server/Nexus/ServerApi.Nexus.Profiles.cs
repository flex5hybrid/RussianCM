using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared._RuCM.Qualifications;
using Content.Shared._RMC14.LinkAccount;
using Content.Shared._RMC14.Roles;
using Content.Shared.Administration;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Round.Roles;
using Content.Shared.Mind;
using Content.Shared.Players.PlayTimeTracking;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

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
        => requirement is RoleTimeRequirement or DepartmentTimeRequirement or OverallPlaytimeRequirement
            or TotalJobsTimeRequirement or TotalDepartmentsTimeRequirement;

    internal static TimeSpan NexusRequiredTime(JobRequirement requirement) => requirement switch
    {
        RoleTimeRequirement role => role.Time,
        DepartmentTimeRequirement department => department.Time,
        OverallPlaytimeRequirement overall => overall.Time,
        TotalJobsTimeRequirement jobs => jobs.Time,
        TotalDepartmentsTimeRequirement departments => departments.Time,
        _ => throw new ArgumentOutOfRangeException(nameof(requirement)),
    };

    private static bool NexusApplicationRole(JobPrototype job)
        => job.Whitelisted && job.SetPreference && !job.Hidden && !job.Abstract &&
           (job.IsSynthetic || !QualificationRules.IsDrillInstructor(job.ID)) &&
           job.ID != BoostyYautjaWhitelist.JobId && job.WhitelistParent?.Id != BoostyYautjaWhitelist.JobId;

    internal bool NexusCanApplyForRole(JobPrototype job)
        => NexusApplicationRole(job) && KabanJobCatalog.Jobs(_prototypeManager).Any(item => item.ID == job.ID);

    internal async Task<bool> NexusHasRoleAccessAsync(Guid player, string role, CancellationToken cancel = default)
    {
        var grants = (await _db.GetJobWhitelists(player, cancel)).ToHashSet(StringComparer.Ordinal);
        var times = (await _db.GetPlayTimes(player, cancel)).ToDictionary(entry => entry.Tracker, entry => entry.TimeSpent);
        return await RunOnMainThread(() => _prototypeManager.TryIndex<JobPrototype>(role, out var job) &&
            NexusHasRoleAccess(job, grants, times));
    }

    // Mirror JobWhitelistManager.IsAllowed for public jobs using persisted data when no game session exists.
    internal bool NexusHasRoleAccess(JobPrototype job, IReadOnlySet<string> grants, IReadOnlyDictionary<string, TimeSpan> times)
    {
        if (!job.Whitelisted || !_config.GetCVar(CCVars.GameRoleWhitelist) || HasGrant(job.ID, true))
            return true;

        if (job.CMUWhitelistAlternatives.Any(alternative => HasGrant(alternative, false)))
            return true;

        return job.CMUWhitelistPlaytimeBypass.Count > 0 && (!_config.GetCVar(CCVars.GameRoleTimers) ||
            job.CMUPlaytimeBypassMet(_entityManager, _prototypeManager, times, out _));

        bool HasGrant(ProtoId<JobPrototype> id, bool direct)
        {
            HashSet<ProtoId<JobPrototype>> visited = [];
            while (visited.Add(id) && _prototypeManager.TryIndex(id, out var current))
            {
                if (grants.Contains(id.Id) || direct && !current.Whitelisted)
                    return true;
                if (current.WhitelistParent is not {} parent)
                    break;
                id = parent;
            }
            return false;
        }
    }

    private async Task<object> NexusRolePageAsync(Guid player, int offset, bool staff, string? search,
        bool whitelist, CancellationToken cancel)
    {
        if (staff)
            return await RunOnMainThread(() => NexusRolePage(offset, true, search));

        var grants = (await _db.GetJobWhitelists(player, cancel)).ToHashSet(StringComparer.Ordinal);
        var times = (await _db.GetPlayTimes(player, cancel)).ToDictionary(entry => entry.Tracker, entry => entry.TimeSpent);
        return await RunOnMainThread(() => NexusRolePage(offset, false, search, whitelist, grants, times));
    }

    internal object NexusRolePage(int offset, bool staff = false, string? search = null, bool whitelist = false,
        IReadOnlySet<string>? grants = null, IReadOnlyDictionary<string, TimeSpan>? times = null)
    {
        var roles = _entityManager.System<SharedRoleSystem>();
        var available = KabanJobCatalog.Jobs(_prototypeManager)
            .Where(job => !job.Abstract && (whitelist ? NexusApplicationRole(job) :
                staff || job.Whitelisted || roles.GetRoleRequirements(job)?.Any(NexusTimeRequirement) == true))
            .Select(job => new { id = job.ID, name = KabanJobCatalog.DisplayName(job), job })
            .Where(job => string.IsNullOrEmpty(search) || job.id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                          job.name.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(job => job.name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(job => job.id, StringComparer.Ordinal).ToArray();
        var whitelistEnabled = _config.GetCVar(CCVars.GameRoleWhitelist);
        var page = available.Skip(offset).Take(NexusPageSize).Select(item =>
        {
            var hasAccess = grants == null || times == null ? (bool?) null : NexusHasRoleAccess(item.job, grants, times);
            return new
            {
                item.id, item.name, whitelisted = item.job.Whitelisted, hasAccess,
                canApply = whitelistEnabled && hasAccess == false && NexusApplicationRole(item.job),
            };
        }).ToArray();
        return new { total = available.Length, whitelistEnabled, roles = page };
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
        var grants = (await _db.GetJobWhitelists(actor.PlayerId, cancel)).ToHashSet(StringComparer.Ordinal);
        var progress = await RunOnMainThread(() => NexusRoleProgress(role, times, grants));

        if (progress == null)
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
        else
            await context.RespondJsonAsync(progress);
    }

    internal long NexusCurrentSeconds(JobRequirement requirement, IReadOnlyDictionary<string, TimeSpan> times)
    {
        // TotalJobsTimeRequirement and TotalDepartmentsTimeRequirement count each tracker only once.
        if (requirement is TotalJobsTimeRequirement or TotalDepartmentsTimeRequirement)
        {
            var jobs = NexusTimeGroup(requirement).Jobs;
            var total = TimeSpan.Zero;
            foreach (var groupTracker in jobs.Select(job => _prototypeManager.Index(job).PlayTimeTracker.Id).Distinct())
                total += times.GetValueOrDefault(groupTracker);
            return (long) total.TotalSeconds;
        }

        if (requirement is DepartmentTimeRequirement department)
        {
            // DepartmentTimeRequirement.Check counts each job, including shared playtime trackers.
            var sum = TimeSpan.Zero;
            foreach (var role in _prototypeManager.Index(department.Department).Roles)
                sum += times.GetValueOrDefault(_prototypeManager.Index(role).PlayTimeTracker.Id);
            return (long) sum.TotalSeconds;
        }

        var tracker = requirement switch
        {
            OverallPlaytimeRequirement => PlayTimeTrackingShared.TrackerOverall.Id,
            RoleTimeRequirement timer => timer.Role.Id,
            _ => throw new ArgumentOutOfRangeException(nameof(requirement)),
        };
        return (long) times.GetValueOrDefault(tracker).TotalSeconds;
    }

    private (string? Name, IEnumerable<ProtoId<JobPrototype>> Jobs) NexusTimeGroup(JobRequirement requirement)
    {
        if (requirement is TotalJobsTimeRequirement jobs &&
            _prototypeManager.Index(jobs.Group).TryComp(out JobGroupComponent? roles, _entityManager.ComponentFactory))
            return (_loc.GetString(roles.Name), roles.Jobs);
        if (requirement is TotalDepartmentsTimeRequirement departments &&
            _prototypeManager.Index(departments.Group).TryComp(out DepartmentGroupComponent? group, _entityManager.ComponentFactory))
            return (_loc.GetString(group.Name), group.Departments.SelectMany(id => _prototypeManager.Index(id).Roles));
        return (null, []);
    }

    internal object? NexusRoleProgress(string role, IReadOnlyDictionary<string, TimeSpan> times,
        IReadOnlySet<string>? grants = null)
    {
        if (!_prototypeManager.TryIndex<JobPrototype>(role, out var job) || job.Abstract || job.Hidden ||
            !job.SetPreference || !KabanJobCatalog.Jobs(_prototypeManager).Any(item => item.ID == role))
            return null;

        var requirements = _entityManager.System<SharedRoleSystem>().GetRoleRequirements(job);
        var names = NexusTrackerNames(requirements?.OfType<RoleTimeRequirement>().Select(item => item.Role.Id) ?? []);
        var timersEnabled = _config.GetCVar(CCVars.GameRoleTimers);
        var relevant = requirements?.Where(NexusTimeRequirement)
            .Select(requirement =>
            {
                var met = requirement.Check(_entityManager, _prototypeManager, null, times, out var explanation);
                var name = requirement switch
                {
                    RoleTimeRequirement timer => names.GetValueOrDefault(timer.Role.Id),
                    DepartmentTimeRequirement department => _loc.GetString(_prototypeManager.Index(department.Department).Name),
                    TotalJobsTimeRequirement or TotalDepartmentsTimeRequirement => NexusTimeGroup(requirement).Name,
                    _ => null,
                };
                return new
                {
                    met = !timersEnabled || met, text = timersEnabled ? explanation?.ToString() : null,
                    name, requiredSeconds = (long) NexusRequiredTime(requirement).TotalSeconds,
                    currentSeconds = NexusCurrentSeconds(requirement, times),
                    inverted = requirement.Inverted,
                };
            }).ToArray() ?? [];
        var whitelistEnabled = _config.GetCVar(CCVars.GameRoleWhitelist);
        var hasAccess = NexusHasRoleAccess(job, grants ?? new HashSet<string>(), times);
        return new
        {
            roleId = job.ID, role = KabanJobCatalog.DisplayName(job), whitelisted = job.Whitelisted,
            whitelistEnabled, hasAccess, canApply = whitelistEnabled && !hasAccess && NexusApplicationRole(job),
            govforTraining = job.RoundSide == RoundJobSide.Govfor && !job.IsSynthetic,
            timersEnabled, requirements = relevant,
        };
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

        await context.RespondJsonAsync(await NexusPublicViewAsync(account.UserId.UserId, account.LastSeenUserName, cancel));
    }
}
