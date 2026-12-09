using System.Linq;
using Content.Server.Mind;
using Content.Shared.CMU14.Objectives.Directives;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>Fills survivor slots from nightmare markers on the active ground map.</summary>
public sealed partial class CMUSurvivorScaledSpawnSystem : EntitySystem
{
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public Queue<Entity<CMUSurvivorScaledSpawnerComponent>> GetMarkers(string group, MapId map, int limit)
    {
        var markers = new List<Entity<CMUSurvivorScaledSpawnerComponent>>();
        var query = EntityQueryEnumerator<CMUSurvivorScaledSpawnerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var marker, out var xform))
        {
            if (marker.Group == group && xform.MapID == map && !EntityManager.IsQueuedForDeletion(uid))
                markers.Add((uid, marker));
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

            var xform = Transform(marker.Owner);
            var body = SpawnAtPosition(marker.Comp.Prototype, xform.Coordinates);
            _transform.SetLocalRotation(body, xform.LocalRotation);
            objectives.UnionWith(marker.Comp.SurvivorObjectives);
            QueueDel(marker.Owner);
            return true;
        }

        return false;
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
