using System.Globalization;
using Content.Server.Station.Systems;
using Content.Shared._RMC14.Announce;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Intel;
using Content.Shared._RMC14.Marines;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems; // CMU14
using Content.Shared.CMU14.Marines; // CMU14
using Content.Shared._RMC14.RMCClock;
using Content.Shared._RMC14.Roles;
using Content.Shared._RMC14.Rules;
using Content.Shared._RMC14.Survivor;
using Content.Shared.GameTicking.Components;
using Content.Shared.Ghost;
using Content.Shared.Ghost.Components; // CMU14
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Content.Shared.CMU14.Rules.FirstDeployment;
using Content.Shared.CMU14.Announce.Overlay;
using Content.Server._RMC14.Rules;

namespace Content.Server.CMU14.Rules.FirstDeployment;

public sealed class CMUFirstDeploymentSystem : EntitySystem
{
    [Dependency] private CMUAnnouncementOverlaySystem _announcementOverlay = default!;
    [Dependency] private CMDistressSignalRuleSystem _distressSignal = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private ISharedPlayerManager _player = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private RMCClockSystem _clock = default!;
    [Dependency] private RMCPlanetSystem _planet = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!; // CMU14

    public override void Initialize()
    {
        SubscribeLocalEvent<DropshipLaunchedFromWarshipEvent>(OnDropshipLaunchedFromWarship);
    }

    private void OnDropshipLaunchedFromWarship(ref DropshipLaunchedFromWarshipEvent ev)
    {
        if (ev.Dropship.Comp.Destination is not { } destination ||
            !TryComp(destination, out TransformComponent? destinationTransform) ||
            !_planet.IsOnPlanet(destinationTransform))
        {
            return;
        }

        var query = EntityQueryEnumerator<CMUFirstDeploymentComponent, ActiveGameRuleComponent>();
        while (query.MoveNext(out var deployment, out _))
        {
            if (deployment.Announced || deployment.AnnounceAt != null)
                continue;

            deployment.WarshipName = GetWarshipName(ev.Warship);
            deployment.Warship = ev.Warship; // CMU14
            deployment.AnnounceAt = _timing.CurTime + deployment.Delay;
        }
    }

    private void Announce(CMUFirstDeploymentComponent deployment)
    {
        var operation = _distressSignal.OperationName;
        var planet = _distressSignal.SelectedPlanetMapName;
        if (string.IsNullOrWhiteSpace(operation) || string.IsNullOrWhiteSpace(planet))
        {
            Log.Warning("Could not show the first deployment announcement because the operation or planet name was missing.");
            return;
        }

        var warship = deployment.WarshipName ?? GetAnyWarshipName();
        if (warship == null)
        {
            Log.Warning("Could not show the first deployment announcement because the warship name was missing.");
            return;
        }

        var title = FormatOperationName(operation);
        var time = FormatTime(_clock.GetWorldTime());
        var recipients = new Dictionary<LocId, Filter>();
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { } entity || !IsRecipient(entity, deployment.Warship)) // CMU14
                continue;

            var assignment = GetAssignment(CompOrNull<OriginalRoleComponent>(entity)?.Job) ?? deployment.DefaultAssignment;
            if (!recipients.TryGetValue(assignment, out var filter))
            {
                filter = Filter.Empty();
                recipients.Add(assignment, filter);
            }

            filter.AddPlayer(session);
        }

        foreach (var (assignment, filter) in recipients)
        {
            var text = Loc.GetString("cmu-announcement-first-deployment-message",
                ("time", time),
                ("planet", planet),
                ("assignment", Loc.GetString(assignment, ("warship", warship))));

            _announcementOverlay.Show(new CMUAnnouncementOverlay(deployment.Overlay, text, Title: title), filter);
        }
    }

    private bool IsRecipient(EntityUid entity, EntityUid? warship)
    {
        // CMU14: only the launching warship's crew, other factions sail their own ships.
        if (warship is { } ship &&
            (!TryComp(ship, out TransformComponent? shipXform) ||
             !_zLevels.IsSameZNetwork(Transform(entity).MapID, shipXform.MapID)))
        {
            return false;
        }

        return HasComp<MarineComponent>(entity) &&
               !HasComp<GhostComponent>(entity) &&
               !HasComp<RMCSurvivorComponent>(entity) &&
               !HasComp<IntelRescueSurvivorObjectiveComponent>(entity) &&
               TryComp(entity, out MobStateComponent? mobState) &&
               mobState.CurrentState != MobState.Dead &&
               !_planet.IsOnPlanet(Transform(entity));
    }

    private LocId? GetAssignment(ProtoId<JobPrototype>? job)
    {
        if (job is not { } jobId || !_prototypes.TryIndex(jobId, out var jobPrototype))
            return null;

        if (jobPrototype.FirstDeploymentAssignment is { } jobAssignment)
            return jobAssignment;

        if (!_jobs.TryGetAllDepartments(jobId, out var departments))
            return null;

        departments.Sort((a, b) => b.Weight.CompareTo(a.Weight));
        foreach (var department in departments)
        {
            if (department.FirstDeploymentAssignment is { } departmentAssignment)
                return departmentAssignment;
        }

        return null;
    }

    private string FormatTime(DateTime worldDate)
    {
        return Loc.GetString("cmu-announcement-first-deployment-time",
            ("time", worldDate.ToString("HHmm", CultureInfo.InvariantCulture)),
            ("date", worldDate.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture).ToUpperInvariant()));
    }

    private string FormatOperationName(string operationName)
    {
        const string prefix = "Operation ";
        var name = operationName.Trim();
        if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            name = name[prefix.Length..].TrimStart();

        return Loc.GetString("cmu-announcement-first-deployment-operation", ("name", name)).ToUpperInvariant();
    }

    private string? GetWarshipName(EntityUid warship)
    {
        var station = _station.GetOwningStation(warship) ?? _station.GetStationInMap(Transform(warship).MapID);
        if (station is not { } stationUid)
            return null;

        var name = Name(stationUid).Trim();
        return string.IsNullOrWhiteSpace(name) ? null : name;
    }

    private string? GetAnyWarshipName()
    {
        var query = EntityQueryEnumerator<WarshipComponent>(); // CMU14: AlmayerComponent is WarshipComponent
        while (query.MoveNext(out var warship, out _))
        {
            if (GetWarshipName(warship) is { } name)
                return name;
        }

        return null;
    }

    public override void Update(float frameTime)
    {
        var time = _timing.CurTime;
        var query = EntityQueryEnumerator<CMUFirstDeploymentComponent>();
        while (query.MoveNext(out var deployment))
        {
            if (deployment.Announced ||
                deployment.AnnounceAt is not { } announceAt ||
                time < announceAt)
            {
                continue;
            }

            deployment.AnnounceAt = null;
            deployment.Announced = true;
            Announce(deployment);
        }
    }
}
