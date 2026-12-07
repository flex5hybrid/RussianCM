using System.Linq;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Random;

namespace Content.Server.CMU14.Ops.ThirdParty;

/// <summary>
///     Spawns the survivor-scaled ghost roles (<see cref="CMUSurvivorScaledSpawnerComponent"/>, the nightmare HIG)
///     alongside a roundstart survivor party: the party's <c>scaledSpawns</c> say how many bodies each group gets.
///     The bodies are ordinary ghost roles from the moment they spawn. Unused spawners stay for a later party.
/// </summary>
public sealed partial class CMUSurvivorScaledSpawnSystem : EntitySystem
{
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
            SpawnGroup(group, count);
        }
    }

    /// <summary>Spawns up to <paramref name="count"/> bodies from the <paramref name="group"/> spawners.</summary>
    public int SpawnGroup(string group, int count)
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
        foreach (var (uid, spawner) in spawners.OrderBy(spawner => spawner.Spawner.Priority).Take(count))
        {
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

        return spawned;
    }
}
