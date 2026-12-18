using System.Linq;
using System.Numerics;
using Content.Server._RMC14.Dropship;
using Content.Server._RMC14.Rules;
using Content.Shared.Bed.Cryostorage;
using Content.Server.GameTicking;
using Content.Server.CMU14.Round;
using Content.Server.CMU14.Fax;
using Content.Server.Mind;
using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Rules;
using Content.Shared._RMC14.Marines.HyperSleep;
using Content.Shared.CMU14.Dropship;
using Content.Shared.CMU14.Round;
using Content.Shared.Shuttles.Components;
using Content.Shared.GameTicking;
using Content.Shared.Maps;
using Content.Shared.CMU14.Objectives.Directives;
using Content.Shared.CMU14.Threats;
using Robust.Server.Player;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
///     Spawns the survivor-scaled ghost roles (<see cref="CMUSurvivorScaledSpawnerComponent"/>, the nightmare HIG)
///     alongside a roundstart survivor party: the party's <c>scaledSpawns</c> say how many bodies each group gets, on
///     top of its own roster. Spawners on an off-world ship are loaded with it first
///     (<see cref="CMUScaledSpawnMapLoaderComponent"/>). A party with a <c>survivorReplacementGroup</c> instead has
///     those markers take slots in its roster (<see cref="GetMarkers"/>, <see cref="TrySpawnNext"/>).
///     The bodies are ordinary ghost roles from the moment they spawn. Unused spawners stay for a later party.
///     A nightmare scenario with brackets (the Charon's Crucible HIG) brings its scaled spawns even when no survivor
///     party carried them in (<see cref="UpdateNightmare"/>).
/// </summary>
public sealed partial class CMUSurvivorScaledSpawnSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private DropshipSystem _dropship = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private CMUUnclaimedPodDespawnSystem _podDespawn = default!;
    [Dependency] private CMUGovforCicFaxSystem _govforCicFax = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private ITileDefinitionManager _tileDefs = default!;
    [Dependency] private AuRoundSystem _auRound = default!;
    [Dependency] private CMDistressSignalRuleSystem _distressSignal = default!;
    [Dependency] private IPlayerManager _players = default!;

    /// <summary>
    ///     Dropships waiting to land. The landing pad can sit in a map insert, which MapInsertSystem merges into the
    ///     planet grid a moment after loading (deleting the insert's own grid), so the flight waits until that's done.
    /// </summary>
    private readonly List<(string Faction, TimeSpan At)> _pendingLandings = new();
    private static readonly TimeSpan LandingDelay = TimeSpan.FromSeconds(2);

    private readonly HashSet<ProtoId<GameMapPrototype>> _loadedMaps = new();

    private static readonly TimeSpan NightmareFallbackDelay = TimeSpan.FromSeconds(10);

    /// <summary>When to check that the nightmare's scaled spawns came in. Null when there is nothing to check.</summary>
    private TimeSpan? _nightmareCheckAt;

    /// <summary>Whether a survivor party already spawned scaled bodies this round.</summary>
    private bool _scaledSpawnsSpawned;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUSurvivorPartySpawnedEvent>(OnSurvivorPartySpawned);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
        SubscribeLocalEvent<RulePlayerJobsAssignedEvent>(OnJobsAssigned);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _loadedMaps.Clear();
        _pendingLandings.Clear();
        _nightmareCheckAt = null;
        _scaledSpawnsSpawned = false;
    }

    private void OnJobsAssigned(RulePlayerJobsAssignedEvent ev)
    {
        ScheduleNightmareCheck();
    }

    /// <summary>Checks shortly that the active nightmare's scaled spawns came in, spawning them if not.</summary>
    public void ScheduleNightmareCheck()
    {
        _nightmareCheckAt = _timing.CurTime + NightmareFallbackDelay;
    }

    private void UpdateNightmare()
    {
        if (_nightmareCheckAt is not { } at || _timing.CurTime < at)
            return;

        _nightmareCheckAt = null;
        if (_scaledSpawnsSpawned || !TryGetNightmareBracket(out var party))
            return;

        Log.Info($"Nightmare {_distressSignal.ActiveNightmareScenario} is active but no survivor party brought its bodies: spawning the {party.ID} bracket's.");
        SpawnScaled(party, new List<EntityUid>());
    }

    /// <summary>The active nightmare's bracket party for the current player count, if the nightmare has brackets.</summary>
    private bool TryGetNightmareBracket(out ThirdPartyPrototype party)
    {
        party = default!;
        // The RMC CMDistressSignal rule loads its own planet; the CMU presets keep it in AuRoundSystem.
        var planet = _gameTicker.IsGameRuleActive<CMDistressSignalRuleComponent>()
            ? _distressSignal.SelectedPlanet
            : _auRound.GetSelectedPlanet();

        if (_distressSignal.ActiveNightmareScenario is not { Length: > 0 } active ||
            planet?.NightmareScenarios?.FirstOrDefault(s => s.ScenarioName == active) is not { } scenario ||
            scenario.Brackets.Count == 0)
        {
            return false;
        }

        var brackets = scenario.Brackets.Values
            .Select(id => _prototypes.TryIndex(id, out var proto) ? proto : null)
            .OfType<ThirdPartyPrototype>()
            .OrderBy(proto => proto.MinPlayers)
            .ToList();

        if (brackets.Count == 0)
            return false;

        // The bracket whose range holds the player count, the smallest below every range, the largest above.
        var players = _players.PlayerCount;
        party = brackets.FirstOrDefault(proto => players >= proto.MinPlayers && players <= proto.MaxPlayers) ??
                (players < brackets[0].MinPlayers ? brackets[0] : brackets[^1]);
        return true;
    }

    /// <summary>
    ///     Up to <paramref name="limit"/> of the group's markers on <paramref name="map"/>, lowest priority first.
    ///     A marker whose <see cref="CMUSurvivorScaledSpawnerComponent.MinimumCount"/> is above the limit is left out
    ///     (the Support Synthetic only comes with a big enough team).
    /// </summary>
    public Queue<Entity<CMUSurvivorScaledSpawnerComponent>> GetMarkers(string group, MapId map, int limit)
    {
        var markers = new List<Entity<CMUSurvivorScaledSpawnerComponent>>();
        var query = EntityQueryEnumerator<CMUSurvivorScaledSpawnerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var marker, out var xform))
        {
            if (marker.Group == group && xform.MapID == map && limit >= marker.MinimumCount &&
                !EntityManager.IsQueuedForDeletion(uid))
            {
                markers.Add((uid, marker));
            }
        }

        _random.Shuffle(markers);
        return new(markers.OrderBy(marker => marker.Comp.Priority).Take(limit));
    }

    public bool TrySpawnNext(Queue<Entity<CMUSurvivorScaledSpawnerComponent>> markers, HashSet<EntProtoId> objectives)
    {
        while (markers.TryDequeue(out var marker))
        {
            if (TerminatingOrDeleted(marker.Owner) || EntityManager.IsQueuedForDeletion(marker.Owner))
                continue;

            SpawnFrom(marker, objectives);
            return true;
        }

        return false;
    }

    private void OnSurvivorPartySpawned(ref CMUSurvivorPartySpawnedEvent ev)
    {
        SpawnScaled(ev.Party, ev.Survivors);
    }

    /// <summary>Spawns the party's <c>scaledSpawns</c> and briefs <paramref name="survivors"/> on their objectives.</summary>
    private void SpawnScaled(ThirdPartyPrototype party, List<EntityUid> survivors)
    {
        if (party.ScaledSpawns.Count == 0)
            return;

        LoadSpawnMaps(party.ScaledSpawns.Keys);
        var objectives = new HashSet<EntProtoId>();
        var spawned = 0;
        foreach (var (group, count) in party.ScaledSpawns)
        {
            spawned += SpawnGroup(group, count, objectives, party.ScaledSpawnsEveryRole.Contains(group));
        }

        if (spawned > 0)
            _scaledSpawnsSpawned = true;

        // only a round that actually got its nightmare bodies (the spawners are mapped on the nightmare insert alone)
        if (spawned > 0 && party.GovforCicFax is { } cicFax)
            _govforCicFax.Schedule(cicFax, party.GovforCicFaxSender, party.GovforCicFaxDelay);

        if (objectives.Count > 0)
            BriefSurvivors(survivors, objectives);
    }

    /// <summary>
    ///     Spawns up to <paramref name="count"/> bodies from the <paramref name="group"/> spawners, on any map.
    ///     With <paramref name="everyRole"/>, one of each role comes first (by priority) before any role doubles up.
    /// </summary>
    public int SpawnGroup(string group, int count, HashSet<EntProtoId> objectives, bool everyRole = false)
    {
        if (count <= 0)
            return 0;

        var markers = new List<Entity<CMUSurvivorScaledSpawnerComponent>>();
        var query = EntityQueryEnumerator<CMUSurvivorScaledSpawnerComponent>();
        while (query.MoveNext(out var uid, out var marker))
        {
            if (marker.Group == group && count >= marker.MinimumCount &&
                !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid))
            {
                markers.Add((uid, marker));
            }
        }

        _random.Shuffle(markers);
        var ordered = markers.OrderBy(marker => marker.Comp.Priority).ToList();
        if (everyRole)
        {
            // The first marker of each role, then everything else, each part still in priority order.
            var roles = new HashSet<EntProtoId>();
            var firsts = ordered.Where(marker => roles.Add(marker.Comp.Prototype)).ToList();
            ordered = firsts.Concat(ordered.Except(firsts)).ToList();
        }

        var spawned = 0;
        foreach (var marker in ordered.Take(count))
        {
            SpawnFrom(marker, objectives);
            spawned++;
        }

        if (spawned < count) // a smaller insert than the bracket
            Log.Warning($"Survivor party wanted {count} {group} bodies but only {spawned} spawners were mapped.");
        else
            Log.Info($"Spawned {spawned} {group} ghost roles for the survivor party.");

        return spawned;
    }

    private void SpawnFrom(Entity<CMUSurvivorScaledSpawnerComponent> marker, HashSet<EntProtoId> objectives)
    {
        var xform = Transform(marker.Owner);
        var body = SpawnAtPosition(marker.Comp.Prototype, xform.Coordinates);
        _transform.SetLocalRotation(body, xform.LocalRotation);
        objectives.UnionWith(marker.Comp.SurvivorObjectives);
        if (marker.Comp.HyperSleep && TryInsertHyperSleep(body) &&
            marker.Comp.UnclaimedDespawnDelay is { } despawnDelay)
        {
            _podDespawn.Track(body, despawnDelay);
        }

        QueueDel(marker.Owner);
    }

    /// <summary>
    ///     Loads the off-world ships named by <see cref="CMUScaledSpawnMapLoaderComponent"/> markers, once per round,
    ///     so the spawners aboard them can be used.
    /// </summary>
    public void LoadSpawnMaps(IEnumerable<string> groups)
    {
        var partyGroups = groups.ToHashSet();
        var landDropships = new HashSet<string>();
        var loaders = new List<Entity<CMUScaledSpawnMapLoaderComponent>>();
        var query = EntityQueryEnumerator<CMUScaledSpawnMapLoaderComponent>();
        while (query.MoveNext(out var uid, out var loader))
        {
            if (TerminatingOrDeleted(uid) || EntityManager.IsQueuedForDeletion(uid))
                continue;

            if (loader.Groups.Count == 0 || loader.Groups.Overlaps(partyGroups))
                loaders.Add((uid, loader));
        }

        foreach (var loader in loaders)
        {
            var (uid, map) = (loader.Owner, loader.Comp.Map);
            ClearAroundLoader(loader);
            QueueDel(uid);
            if (loader.Comp.DropshipFaction is { } faction &&
                loader.Comp.DockedGroups.Count > 0 && !loader.Comp.DockedGroups.Overlaps(partyGroups))
            {
                landDropships.Add(faction);
            }

            if (!_loadedMaps.Add(map))
                continue;

            if (!_prototypes.TryIndex(map, out var proto))
            {
                Log.Error($"Scaled spawn map loader {ToPrettyString(uid)} names unknown game map {map}.");
                continue;
            }

            var options = DeserializationOptions.Default with { InitializeMaps = true };
            _gameTicker.LoadGameMap(proto, out _, options);
            Log.Info($"Loaded {map} for the survivor party's off-world ghost roles.");
        }

        foreach (var faction in landDropships)
        {
            _pendingLandings.Add((faction, _timing.CurTime + LandingDelay));
        }
    }

    public override void Update(float frameTime)
    {
        UpdateNightmare();
        if (_pendingLandings.Count == 0)
            return;

        var now = _timing.CurTime;
        for (var i = _pendingLandings.Count - 1; i >= 0; i--)
        {
            var (faction, at) = _pendingLandings[i];
            if (now < at)
                continue;

            _pendingLandings.RemoveAt(i);
            LandDropship(faction);
        }
    }

    /// <summary>Puts the body in the nearest free hypersleep chamber on its grid (the one on its tile when free).</summary>
    private bool TryInsertHyperSleep(EntityUid body)
    {
        // the whole deck, not just close by: spawn order decides who takes which pod, and a short search radius
        // left some bodies standing while pods further down the bay stayed empty
        var grid = Transform(body).GridUid;
        var chambers = new List<Entity<HyperSleepChamberComponent>>();
        var query = EntityQueryEnumerator<HyperSleepChamberComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            if (grid != null && xform.GridUid == grid)
                chambers.Add((uid, comp));
        }

        var bodyPos = _transform.GetWorldPosition(body);
        foreach (var chamber in chambers.OrderBy(c => (_transform.GetWorldPosition(c) - bodyPos).LengthSquared()))
        {
            if (!_container.TryGetContainer(chamber, chamber.Comp.ContainerId, out var container) || container.Count > 0)
                continue;

            if (!_container.Insert(body, container))
                continue;

            // The pod is a cryostorage: a mindless body in it is stored away once the no-mind grace period runs out,
            // so an unclaimed ghost role would vanish before anyone could take it. Spawning in counts as having
            // arrived, the same as a player spawning into cryo.
            if (TryComp<CryostorageContainedComponent>(body, out var cryo))
                cryo.GracePeriodEndTime = null;

            return true;
        }

        Log.Warning($"No free hypersleep chamber near {ToPrettyString(body)}; it wakes standing.");
        return false;
    }

    /// <summary>Sends the faction's dropship from its ship to its faction's landing pad, for a team already groundside.</summary>
    private void LandDropship(string faction)
    {
        Entity<DropshipNavigationComputerComponent>? nav = null;
        var computers = EntityQueryEnumerator<DropshipNavigationComputerComponent, WhitelistedShuttleComponent>();
        while (computers.MoveNext(out var uid, out var computer, out var whitelist))
        {
            if (string.Equals(whitelist.Faction, faction, StringComparison.OrdinalIgnoreCase))
            {
                nav = (uid, computer);
                break;
            }
        }

        if (nav == null)
        {
            Log.Warning($"No {faction} dropship to land for the survivor party.");
            return;
        }

        var pads = EntityQueryEnumerator<DropshipDestinationComponent>();
        while (pads.MoveNext(out var pad, out var destination))
        {
            if (HasComp<CMUDropshipRecallOnlyDestinationComponent>(pad) || destination.Ship != null ||
                !string.Equals(destination.FactionController, faction, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_dropship.FlyTo(nav.Value, pad, null, startupTime: 0.1f, hyperspaceTime: 1f))
            {
                Log.Info($"Landed the {faction} dropship at {ToPrettyString(pad)} for a groundside team.");
                return;
            }
        }

        Log.Warning($"Could not land the {faction} dropship at any of its pads.");
    }

    /// <summary>
    ///     Deletes the loader's <see cref="CMUScaledSpawnMapLoaderComponent.ClearPrototypes"/> in its clear box and lays
    ///     its <see cref="CMUScaledSpawnMapLoaderComponent.ClearTile"/> there.
    /// </summary>
    private void ClearAroundLoader(Entity<CMUScaledSpawnMapLoaderComponent> loader)
    {
        if (loader.Comp.ClearBox is not { } box || loader.Comp.ClearPrototypes.Count == 0)
            return;

        var xform = Transform(loader);
        if (xform.GridUid is not { } grid)
            return;

        var local = xform.LocalPosition;
        var area = new Box2(box.BottomLeft + local, box.TopRight + local);
        var doomed = new List<EntityUid>();
        var children = Transform(grid).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (child == loader.Owner || MetaData(child).EntityPrototype?.ID is not { } id)
                continue;

            if (!area.Contains(Transform(child).LocalPosition))
                continue;

            foreach (var prefix in loader.Comp.ClearPrototypes)
            {
                if (!id.StartsWith(prefix, StringComparison.Ordinal))
                    continue;

                doomed.Add(child);
                break;
            }
        }

        foreach (var ent in doomed)
        {
            QueueDel(ent);
        }

        if (loader.Comp.ClearTile is { } floor && TryComp(grid, out MapGridComponent? gridComp))
        {
            var tile = new Tile(_tileDefs[floor].TileId);
            var tiles = new List<(Vector2i, Tile)>();
            for (var x = (int) MathF.Floor(area.Left); x < (int) MathF.Ceiling(area.Right); x++)
            {
                for (var y = (int) MathF.Floor(area.Bottom); y < (int) MathF.Ceiling(area.Top); y++)
                {
                    if (area.Contains(new Vector2(x + 0.5f, y + 0.5f)))
                        tiles.Add((new Vector2i(x, y), tile));
                }
            }

            _map.SetTiles(grid, gridComp, tiles);
        }

        Log.Info($"Cleared {doomed.Count} entities around {ToPrettyString(loader)} for its off-world map.");
    }

    /// <summary>
    ///     Gives each survivor the objectives: through <see cref="CMUGrantObjectivesComponent"/> when a mind takes the
    ///     body (roundstart minds are assigned after the party spawns), or straight away if it already has one.
    /// </summary>
    public void BriefSurvivors(IEnumerable<EntityUid> survivors, HashSet<EntProtoId> objectives)
    {
        foreach (var survivor in survivors)
        {
            if (TerminatingOrDeleted(survivor))
                continue;

            if (_mind.TryGetMind(survivor, out var mindId, out var mind))
            {
                foreach (var objective in objectives)
                {
                    _mind.TryAddObjective(mindId, mind, objective);
                }

                continue;
            }

            var grant = EnsureComp<CMUGrantObjectivesComponent>(survivor);
            foreach (var objective in objectives)
            {
                if (!grant.Objectives.Contains(objective))
                    grant.Objectives.Add(objective);
            }
        }
    }
}
