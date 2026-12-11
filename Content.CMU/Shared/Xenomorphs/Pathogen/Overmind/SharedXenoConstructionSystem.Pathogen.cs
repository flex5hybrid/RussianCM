using Content.Shared._RMC14.Xenonids.Weeds;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared._RMC14.Xenonids.Construction;

public sealed partial class SharedXenoConstructionSystem
{
    private readonly Queue<EntityUid> _pathogenFrontier = new();
    private readonly HashSet<EntityUid> _visitedPathogenWeeds = new();

    private bool CanPlantRemotePathogenNode(EntityUid user, Entity<MapGridComponent> grid, EntityCoordinates coordinates)
    {
        if (_xenoWeeds.GetWeedsOnFloor(grid, coordinates) is { } existing)
            return FindPathogenWeedSource(user, existing) != null;

        var tile = _mapSystem.CoordinatesToTile(grid, grid, coordinates);
        foreach (var direction in _rmcMap.CardinalDirections)
        {
            if (_rmcMap.HasAnchoredEntityEnumerator(coordinates, out Entity<XenoWeedsComponent> adjacent, direction)
                && _xenoWeeds.CanSpreadWeedsPopup(grid, tile, user, adjacent, false, true)
                && FindPathogenWeedSource(user, adjacent) != null)
                return true;
        }

        return false;
    }

    // Source references survive cuts. Follow live tiles so a severed patch cannot advance remotely.
    public EntityUid? FindPathogenWeedSource(EntityUid user, Entity<XenoWeedsComponent> start)
    {
        _pathogenFrontier.Clear();
        _visitedPathogenWeeds.Clear();
        _pathogenFrontier.Enqueue(start);
        _visitedPathogenWeeds.Add(start);
        while (_pathogenFrontier.TryDequeue(out var uid))
        {
            if (TerminatingOrDeleted(uid) || !TryComp<XenoWeedsComponent>(uid, out var weeds)
                || !Transform(uid).Anchored || !_hive.FromSameHive(user, uid))
                continue;
            if (weeds.IsSource)
                return uid;

            foreach (var direction in _rmcMap.CardinalDirections)
            {
                using var neighbors = _rmcMap.GetAnchoredEntitiesEnumerator<XenoWeedsComponent>(uid, direction);
                while (neighbors.MoveNext(out var next))
                {
                    if (_visitedPathogenWeeds.Add(next))
                        _pathogenFrontier.Enqueue(next);
                }
            }
        }

        return null;
    }
}
