using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Content.Server._RuCM.Qualifications;
using Content.Server.Administration.Managers;
using Content.Server.CMU14.ForceOnForce;
using Content.Server.CMU14.Lobby;
using Content.Server.CMU14.Round;
using Content.Server.Database;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Events;
using Content.Server.GameTicking.Presets;
using Content.Server.Preferences.Managers;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared._RMC14.Rules;
using Content.Shared._RuCM.Kaban;
using Content.Shared._RuCM.Qualifications;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Roles;
using Content.Shared.CMU14.util;
using Content.Shared.Database;
using Content.Shared.Roles;
using Robust.Server.ServerStatus;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Server.Administration;

public sealed partial class ServerApi
{
    // Persistent preferences must not move to another game account when Discord is relinked.
    // The fallback is instance-local and used only when the HTTP gateway is not configured.
    internal string NexusWatchKey(NetUserId user)
    {
        var token = Environment.GetEnvironmentVariable("RUCM_NEXUS_API_TOKEN");
        var key = token is { Length: >= 32 and <= 200 } ? Encoding.UTF8.GetBytes(token) : _nexusDutySalt;
        return Convert.ToHexString(HMACSHA256.HashData(key,
            Encoding.UTF8.GetBytes($"Nexus/notifications/{user.UserId:N}")).AsSpan(0, 16));
    }

    internal sealed record NexusAdmission(Preference? Preferences, Dictionary<string, TimeSpan> Times,
        HashSet<string> Whitelist, HashSet<string> Banned, bool Blocked);

    private async Task NexusLiveAsync(IStatusHandlerContext context, NetUserId user, string path, int offset,
        string? job, string? search, CancellationToken cancel)
    {
        if (job is { Length: > 120 } || search is { Length: > 80 } || job?.Any(char.IsControl) == true ||
            search?.Any(char.IsControl) == true)
        {
            await context.RespondErrorAsync(HttpStatusCode.BadRequest);
            return;
        }

        if (path == "/nexus/v1/server/maps")
        {
            await context.RespondJsonAsync(await RunOnMainThread(() => NexusMapPage(offset)));
            return;
        }

        // Round/map-only subscribers do not need any database reads for character admission.
        var catalog = path == "/nexus/v1/server/jobs";
        var summary = !catalog && job == "";
        NexusAdmission? admission = null;
        if (!summary && await RunOnMainThread(() => NexusJoining(_entityManager.System<GameTicker>()) &&
                (catalog || job == null || NexusSlots().ContainsKey(job))))
        {
            var account = await _db.GetPlayerRecordByUserId(user, cancel);
            var blocked = account == null || await NexusPlayerBannedAsync(account);
            var roles = await _db.GetBansAsync(null, user, null, null, includeUnbanned: false, type: BanType.Role);
            cancel.ThrowIfCancellationRequested();
            var now = DateTimeOffset.UtcNow;
            var banned = roles.Where(ban => BanManager.NexusBanActive(ban, now))
                .SelectMany(ban => ban.Roles ?? []).Where(role => role.RoleType == BanManager.DbTypeJob)
                .Select(role => role.RoleId).ToHashSet();
            var preferences = await _db.GetPlayerPreferencesAsync(user, cancel);
            var times = await _db.GetPlayTimes(user.UserId, cancel);
            var whitelist = await _db.GetJobWhitelists(user.UserId, cancel);
            admission = new(preferences, times.ToDictionary(t => t.Tracker, t => t.TimeSpent), whitelist.ToHashSet(),
                banned, blocked);
        }

        var result = await RunOnMainThread(() => NexusLiveSnapshot(user, admission, catalog, offset, job, search?.Trim()));
        await context.RespondJsonAsync(result);
    }

    private static bool NexusJoining(GameTicker ticker) =>
        ticker.RunLevel == GameRunLevel.InRound && !ticker.DisallowLateJoin && ticker.Decoy == null &&
        ticker.CurrentPreset is { ShowInVote: true };

    private Dictionary<string, string> NexusMaps()
    {
        var maps = new Dictionary<string, string>();
        // Map alerts cover the whole public rotation, irrespective of the current population.
        foreach (var preset in _prototypeManager.EnumeratePrototypes<GamePresetPrototype>().Where(p => p.ShowInVote))
        foreach (var id in GamePlanetPoolPrototype.ExpandPlanetIds(_prototypeManager, preset.PlanetPool, preset.SupportedPlanets))
        {
            if (maps.ContainsKey(id) || !_prototypeManager.TryIndex<EntityPrototype>(id, out var proto) ||
                !proto.TryComp(out RMCPlanetMapPrototypeComponent? planet, _componentFactory) || !planet.InRotation)
                continue;
            maps.Add(id, string.IsNullOrWhiteSpace(planet.VoteName) ? planet.MapId : planet.VoteName);
        }
        return maps;
    }

    internal object NexusMapPage(int offset)
    {
        var maps = NexusMaps();
        return new
        {
            total = maps.Count,
            maps = maps.OrderBy(pair => pair.Value, StringComparer.OrdinalIgnoreCase).ThenBy(pair => pair.Key, StringComparer.Ordinal)
                .Skip(offset).Take(NexusPageSize).Select(pair => new { id = pair.Key, name = pair.Value }).ToArray(),
        };
    }

    internal static void AddNexusSlots(Dictionary<string, int?> slots, string id, int? free)
    {
        if (free is <= 0)
            return;
        // Null means the game has no cap, even if another station has a finite number of slots.
        slots[id] = slots.TryGetValue(id, out var count) ? count + free : free;
    }

    private Dictionary<string, int?> NexusSlots()
    {
        var slots = new Dictionary<string, int?>();
        var stations = _entityManager.System<StationJobsSystem>();
        var query = _entityManager.EntityQueryEnumerator<StationJobsComponent>();
        while (query.MoveNext(out var station, out var component))
            foreach (var (id, free) in stations.GetJobs(station, component))
                AddNexusSlots(slots, id.Id, free);
        return slots;
    }

    private Func<JobPrototype, bool> NexusAdmissionCheck(NetUserId user, NexusAdmission? data)
    {
        if (data == null || data.Blocked)
            return _ => false;

        var prefs = IoCManager.Resolve<IServerPreferencesManager>();
        if (_playerManager.TryGetSessionById(user, out var session))
        {
            // Use exactly the same ban, event access, profile and requirement hooks as late join.
            if (prefs.GetPreferencesOrNull(user)?.SelectedCharacter == null || _bans.GetJobBans(user) is not { } bans)
                return _ => false;
            var restrictions = new GetDisallowedJobsEvent(session, bans);
            _entityManager.EventBus.RaiseEvent(EventSource.Local, ref restrictions);
            return job => !bans.Contains(job.ID) && !data.Banned.Contains(job.ID);
        }

        // No fabricated session for offline users. Require positive, persisted admission evidence.
        if (data.Preferences is not { } saved || prefs is not ServerPreferencesManager manager ||
            saved.Profiles.FirstOrDefault(p => p.Slot == saved.SelectedCharacterSlot) is not { } selected)
            return _ => false;
        var profile = manager.ConvertProfiles(selected);
        var qualifications = _entityManager.System<QualificationSystem>();
        var sides = _entityManager.System<ForceOnForceRespawnSystem>();
        var timers = _config.GetCVar(CCVars.GameRoleTimers);
        return job => !data.Banned.Contains(job.ID) && NexusHasRoleAccess(job, data.Whitelist, data.Times) &&
                      sides.CanJoinSide(user, job.RoundSide) &&
                      (qualifications.Mode != QualificationMode.Enforce && !QualificationRules.IsDrillInstructor(job.ID) ||
                       qualifications.CanTakeJob(user.UserId, job.ID)) &&
                      CMUMilitaryHeightRequirement.Check(job, _componentFactory, profile, out _) &&
                      (!timers || JobRequirements.TryRequirementsMet(job, data.Times, out _, _entityManager, _prototypeManager, profile));
    }

    internal object NexusLiveSnapshot(NetUserId user, NexusAdmission? admission, bool catalog, int offset,
        string? job, string? search)
    {
        var ticker = _entityManager.System<GameTicker>();
        var lobby = ticker.RunLevel == GameRunLevel.PreRoundLobby;
        var preset = ticker.Decoy ?? (lobby ? ticker.Preset : ticker.CurrentPreset);
        var mode = preset is { ShowInVote: true } ? preset : null;
        var planet = lobby || ticker.Decoy != null || mode == null ? null :
            _entityManager.System<AuRoundSystem>().GetSelectedPlanetId();
        var mapName = planet == null ? null : NexusMaps().GetValueOrDefault(planet);
        var joining = NexusJoining(ticker);
        var summary = !catalog && job == "";
        var jobs = summary ? [] : KabanJobCatalog.Jobs(_prototypeManager);
        var slots = joining && !summary && admission != null ? NexusSlots() : new Dictionary<string, int?>();
        var allowed = NexusAdmissionCheck(user, admission);
        var events = _entityManager.System<CMUEventAccessSystem>();
        var entries = jobs.Where(role => !role.Abstract && !role.Hidden && role.SetPreference &&
                                         events.CanAccessJob(user, role.ID) &&
                                         (catalog || job == null || role.ID == job))
            .Select(role =>
            {
                var open = slots.TryGetValue(role.ID, out var free) &&
                           mode != null && role.IsAvailableInCharacterSetup(mode.ID) && allowed(role);
                return new { id = role.ID, name = KabanJobCatalog.DisplayName(role), open, slots = open ? free : 0 };
            })
            .Where(role => (catalog || job != null || role.open) && (string.IsNullOrEmpty(search) ||
                           role.name.Contains(search, StringComparison.OrdinalIgnoreCase) || role.id.Contains(search, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(role => role.name, StringComparer.OrdinalIgnoreCase).ThenBy(role => role.id, StringComparer.Ordinal)
            .ToArray();
        return new
        {
            watchKey = NexusWatchKey(user),
            instance = _nexusInstance,
            round = ticker.RoundId,
            phase = lobby ? "lobby" : ticker.RunLevel == GameRunLevel.InRound ? "round" : "end",
            online = _playerManager.PlayerCount,
            capacity = _playerManager.MaxPlayers,
            seconds = lobby ? 0 : Math.Max(0, (long) ticker.RoundDuration().TotalSeconds),
            mode = mode == null ? null : _loc.TryGetString(mode.ModeTitle, out var title) ? title : mode.ModeTitle,
            map = mapName == null ? null : planet,
            mapName,
            joining,
            total = entries.Length,
            jobs = entries.Skip(offset).Take(NexusPageSize).ToArray(),
        };
    }
}
