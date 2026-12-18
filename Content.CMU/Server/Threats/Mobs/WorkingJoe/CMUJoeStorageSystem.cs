using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.Maps;
using Content.Shared.Movement.Events;
using Content.Shared.Physics;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Server.CMU14.Threats.Mobs.WorkingJoe;

/// <summary>
///     Seals a Working Joe in each <see cref="CMUJoeStorageComponent"/> at map init and lets it step out by moving.
/// </summary>
public sealed partial class CMUJoeStorageSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CMUJoeStorageComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<CMUJoeStorageComponent, ContainerRelayMovementEntityEvent>(OnRelayMovement);
        SubscribeLocalEvent<CMUJoeStorageComponent, EntRemovedFromContainerMessage>(OnRemoved);
    }

    private void OnMapInit(Entity<CMUJoeStorageComponent> ent, ref MapInitEvent args)
    {
        var slot = _container.EnsureContainer<ContainerSlot>(ent, ent.Comp.ContainerId);
        if (slot.ContainedEntity != null)
            return;

        SpawnInContainerOrDrop(ent.Comp.Spawn, ent, ent.Comp.ContainerId);
    }

    private void OnRelayMovement(Entity<CMUJoeStorageComponent> ent, ref ContainerRelayMovementEntityEvent args)
    {
        if (!_container.TryGetContainer(ent, ent.Comp.ContainerId, out var container) ||
            !container.Contains(args.Entity))
        {
            return;
        }

        _container.Remove(args.Entity, container, destination: ExitCoordinates(ent));
    }

    /// <summary>The tile in front of the unit, or the unit's own tile when that is walled off.</summary>
    private EntityCoordinates ExitCoordinates(EntityUid storage)
    {
        var xform = Transform(storage);
        if (xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return xform.Coordinates;

        var front = _map.TileIndicesFor(gridUid, grid, xform.Coordinates) + xform.LocalRotation.GetCardinalDir().ToIntVec();
        if (_turf.IsTileBlocked(gridUid, front, CollisionGroup.Impassable, grid))
            return xform.Coordinates;

        return _map.GridTileToLocal(gridUid, grid, front);
    }

    private void OnRemoved(Entity<CMUJoeStorageComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != ent.Comp.ContainerId || ent.Comp.Emptied || TerminatingOrDeleted(ent))
            return;

        ent.Comp.Emptied = true;
        var xform = Transform(ent);

        // An unclaimed survivor Joe that despawns leaves quietly.
        if (!TerminatingOrDeleted(args.Entity))
            _audio.PlayPvs(ent.Comp.ExitSound, xform.Coordinates);

        if (ent.Comp.Empty is not { } empty)
            return;

        var unit = Spawn(empty, xform.Coordinates);
        _transform.SetLocalRotation(unit, xform.LocalRotation);
        QueueDel(ent);
    }
}
