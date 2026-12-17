using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Database;
using Content.Shared._RuCM.Kaban;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Players.PlayTimeTracking;
using Robust.Shared.Network;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    [Flags]
    internal enum PublicFields { None = 0, Roles = 1, Characters = 2, Activity = 4 }

    // RUCM_NEXUS_PUBLIC_PROFILE_IDS is checked by NexusPublicProfileAsync before any projection.
    // A malformed or duplicate grant for this UUID cannot broaden its public profile.
    internal static PublicFields NexusVisibility(Guid player, string? grants)
    {
        if (player == Guid.Empty || string.IsNullOrWhiteSpace(grants))
            return PublicFields.None;

        var fields = PublicFields.None;
        foreach (var grant in grants.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var split = grant.IndexOf('=');
            var key = split < 0 ? grant : grant[..split].Trim();
            if (!Guid.TryParseExact(key, "D", out var target) || target != player)
                continue;
            if (fields != PublicFields.None || split < 0)
                return PublicFields.None;
            foreach (var token in grant[(split + 1)..].Split(',', StringSplitOptions.TrimEntries))
            {
                var field = token switch
                {
                    "roles" => PublicFields.Roles,
                    "characters" => PublicFields.Characters,
                    "activity" => PublicFields.Activity,
                    _ => PublicFields.None,
                };
                if (field == PublicFields.None || (fields & field) != 0)
                    return PublicFields.None;
                fields |= field;
            }
        }
        return fields;
    }

    private async Task<object> NexusPublicViewAsync(Guid player, string account, CancellationToken cancel)
    {
        var fields = NexusVisibility(player, Environment.GetEnvironmentVariable("RUCM_NEXUS_PUBLIC_FIELDS"));
        var timers = await _db.GetPlayTimes(player, cancel);
        var profiles = fields.HasFlag(PublicFields.Characters)
            ? (await _db.GetPlayerPreferencesAsync(new NetUserId(player), cancel))?.Profiles : null;
        var rounds = 0;
        if (fields.HasFlag(PublicFields.Activity))
        {
            // NexusRoundStarts only considers rounds with a recorded CMURoundOutcome.
            var now = DateTime.UtcNow;
            rounds = (await _db.NexusRoundStarts(player, now.AddDays(-30), cancel)).Count(start => start <= now);
        }

        if ((fields & (PublicFields.Roles | PublicFields.Characters)) == 0)
            return NexusPublicView(fields, account, timers, [], rounds);

        return await RunOnMainThread(() => NexusPublicView(fields, account, timers, profiles ?? [], rounds));
    }

    // Construct a new allowlisted response. Never serialize a database model or a private profile DTO here.
    internal object NexusPublicView(PublicFields fields, string account, List<PlayTime> timers,
        IEnumerable<Profile> profiles, int rounds)
    {
        var view = new Dictionary<string, object?>
        {
            ["account"] = account,
            ["playtimeSeconds"] = NexusOverallSeconds(timers),
        };
        if (fields.HasFlag(PublicFields.Roles))
            view["roles"] = NexusPublicRoles(timers);
        if (fields.HasFlag(PublicFields.Characters))
        {
            var characters = new List<object>();
            foreach (var profile in profiles.OrderBy(item => item.Slot))
            {
                if (string.IsNullOrWhiteSpace(profile.CharacterName) || string.IsNullOrWhiteSpace(profile.Species) ||
                    !_prototypeManager.TryIndex<SpeciesPrototype>(profile.Species, out var prototype) ||
                    !_loc.TryGetString(prototype.Name, out var species) || string.IsNullOrWhiteSpace(species))
                    continue;

                characters.Add(new { name = profile.CharacterName, species });
                if (characters.Count == 3)
                    break;
            }
            view["characters"] = characters;
        }
        if (fields.HasFlag(PublicFields.Activity))
            view["rounds30"] = rounds;
        return view;
    }

    private object[] NexusPublicRoles(List<PlayTime> timers)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var job in KabanJobCatalog.Jobs(_prototypeManager)
                     .Where(job => !job.Abstract && !job.Hidden && job.SetPreference)
                     .OrderByDescending(job => job.BasePlaytimeTracker))
        {
            var id = job.PlayTimeTracker.Id;
            if (id == PlayTimeTrackingShared.TrackerOverall.Id || names.ContainsKey(id) ||
                !_prototypeManager.TryIndex<PlayTimeTrackerPrototype>(id, out var tracker) || !tracker.ShowInStatsMenu)
                continue;

            var label = string.IsNullOrWhiteSpace(job.SpawnMenuRoleName) ? job.Name : job.SpawnMenuRoleName;
            if (tracker.Name is { } key && _loc.TryGetString(key, out var localized))
                names[id] = localized;
            else if (_loc.TryGetString(label, out _))
                names[id] = KabanJobCatalog.DisplayName(job);
        }

        return timers.Where(timer => timer.TimeSpent >= TimeSpan.FromSeconds(1) &&
                          !string.IsNullOrWhiteSpace(names.GetValueOrDefault(timer.Tracker)))
            .OrderByDescending(timer => timer.TimeSpent).ThenBy(timer => timer.Tracker, StringComparer.Ordinal)
            .DistinctBy(timer => timer.Tracker).Take(3)
            .Select(timer => new { name = names[timer.Tracker], seconds = (long) timer.TimeSpent.TotalSeconds })
            .ToArray();
    }
}
