using System.Linq;
using Content.Server.Mind;
using Content.Shared.CMU14.Objectives.Directives;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
///     Spawns the survivor-scaled ghost roles (<see cref="CMUSurvivorScaledSpawnerComponent"/>, the nightmare HIG)
///     alongside a roundstart survivor party: the party's <c>scaledSpawns</c> say how many bodies each group gets.
///     The bodies are ordinary ghost roles from the moment they spawn. Unused spawners stay for a later party.
/// </summary>
public sealed partial class CMUSurvivorScaledSpawnSystem : EntitySystem
{
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUSurvivorPartySpawnedEvent>(OnSurvivorPartySpawned);
    }

    private void OnSurvivorPartySpawned(ref CMUSurvivorPartySpawnedEvent ev)
    {
        foreach (var (group, count) in ev.Party.ScaledSpawns)
        {
            SpawnGroup(group, count, ev.Survivors);
        }
    }

    /// <summary>Spawns up to <paramref name="count"/> bodies from the <paramref name="group"/> spawners.</summary>
    public int SpawnGroup(string group, int count, List<EntityUid>? survivors = null)
    {
        if (count <= 0)
            return 0;

        var spawners = new List<(EntityUid Uid, CMUSurvivorScaledSpawnerComponent Spawner)>();
        var query = EntityQueryEnumerator<CMUSurvivorScaledSpawnerComponent>();
        while (query.MoveNext(out var uid, out var spawner))
        {
            if (spawner.Group == group && !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid))
                spawners.Add((uid, spawner));
        }

        // a planet or round without this group's insert just spawns none
        if (spawners.Count == 0)
            return 0;

        _random.Shuffle(spawners);
        var spawned = 0;
        var objectives = new HashSet<EntProtoId>();
        foreach (var (uid, spawner) in spawners.OrderBy(spawner => spawner.Spawner.Priority).Take(count))
        {
            objectives.UnionWith(spawner.SurvivorObjectives);
            var xform = Transform(uid);
            var body = SpawnAtPosition(spawner.Prototype, xform.Coordinates);
            _transform.SetLocalRotation(body, xform.LocalRotation);
            QueueDel(uid);
            spawned++;
        }

        if (spawned < count) // a smaller insert than the bracket
            Log.Warning($"Survivor party wanted {count} {group} bodies but only {spawned} spawners were mapped.");
        else
            Log.Info($"Spawned {spawned} {group} ghost roles for the survivor party.");

        if (survivors != null && objectives.Count > 0)
            BriefSurvivors(survivors, objectives);

        return spawned;
    }

    /// <summary>
    ///     Gives each survivor the objectives: through <see cref="CMUGrantObjectivesComponent"/> when a mind takes the
    ///     body (roundstart minds are assigned after the party spawns), or straight away if it already has one.
    /// </summary>
    private void BriefSurvivors(List<EntityUid> survivors, HashSet<EntProtoId> objectives)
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
