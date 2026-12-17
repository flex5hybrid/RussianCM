using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuMC14.Nexus.Identity;
using Content.Shared.Administration;
using Content.Shared.Players.PlayTimeTracking;
using Content.Shared.Roles;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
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
        var rounds = await _db.GetNexusRoundHistory(player, offset, NexusPageSize, cancel);
        var access = await RunOnMainThread(() => (Allowed: NexusStaff(actor, AdminFlags.ViewNotes) != null,
            Online: _playerManager.TryGetSessionById(user, out _)));
        if (!access.Allowed)
        {
            await context.RespondErrorAsync(HttpStatusCode.Forbidden);
            return;
        }

        AuditNexus(actor, "profile.staff", player.ToString());
        await context.RespondJsonAsync(new
        {
            account = account.LastSeenUserName, player, lastSeen = account.LastSeenTime,
            discord = accountLink?.DiscordId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            online = access.Online,
            characters = preferences?.Profiles.OrderBy(profile => profile.Slot).Select(profile => new
            {
                name = profile.CharacterName, profile.Species, profile.Age, profile.FlavorText, profile.FullDescription,
                profile.HairName, profile.HairColor, profile.EyeColor, profile.SkinColor,
            }),
            trackers = playtime.OrderBy(entry => entry.Tracker).Skip(offset).Take(NexusPageSize)
                .Select(entry => new { id = entry.Tracker, seconds = (long) entry.TimeSpent.TotalSeconds }),
            rounds,
        });
    }

    private async Task NexusProgressAsync(IStatusHandlerContext context, NexusIdentity actor, string? role, CancellationToken cancel)
    {
        if (role is not { Length: > 0 and <= 120 })
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        var times = (await _db.GetPlayTimes(actor.PlayerId, cancel)).ToDictionary(entry => entry.Tracker, entry => entry.TimeSpent);
        var progress = await RunOnMainThread<object?>(() =>
        {
            if (!_prototypeManager.TryIndex<JobPrototype>(role, out var job) || job.Abstract || job.Hidden)
                return null;

            var requirements = _entityManager.System<SharedRoleSystem>().GetRoleRequirements(job);
            var relevant = requirements?.Where(requirement => requirement is RoleTimeRequirement or DepartmentTimeRequirement)
                .Select(requirement =>
                {
                    var met = requirement.Check(_entityManager, _prototypeManager, null, times, out var explanation);
                    return new { met, text = explanation?.ToString() };
                }).ToArray();
            return new { role = job.LocalizedName, whitelisted = job.Whitelisted, requirements = relevant };
        });

        if (progress == null)
            await context.RespondErrorAsync(HttpStatusCode.NotFound);
        else
            await context.RespondJsonAsync(progress);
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
        var total = trackers.FirstOrDefault(entry => entry.Tracker == PlayTimeTrackingShared.TrackerOverall.Id);
        await context.RespondJsonAsync(new { account = account.LastSeenUserName,
            playtimeSeconds = (long?) total?.TimeSpent.TotalSeconds });
    }
}
