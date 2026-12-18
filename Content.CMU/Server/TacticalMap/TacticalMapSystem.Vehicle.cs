using Content.Shared._RMC14.TacticalMap;
using Content.Shared._RMC14.Vehicle;
using Content.Shared.Buckle.Components;
using Content.Shared.CMU14.Vehicle.Open;
using Content.Shared.Ghost.Components;
using Robust.Shared.Utility;

namespace Content.Server._RMC14.TacticalMap;

public sealed partial class TacticalMapSystem
{
    [Dependency] private VehicleSystem _mapVehicles = default!;
    private TimeSpan _nextVehicleLocator;
    private static readonly SpriteSpecifier.Rsi DefaultVehicleIcon =
        new(new ResPath("/Textures/_RMC14/Interface/map_blips_large.rsi"), "humvee");

    internal EntityUid GetMapPositionSource(EntityUid actor)
    {
        if (HasComp<GhostComponent>(actor))
            return actor;

        if (_mapVehicles.TryResolveControlledVehicle(actor, out var vehicle))
            return vehicle;

        if (TryComp<BuckleComponent>(actor, out var buckle) &&
            TryComp<CMUVehicleSeatComponent>(buckle.BuckledTo, out var seat) &&
            seat.Vehicle is { } hull && !TerminatingOrDeleted(hull))
            return hull;

        return actor;
    }

    internal TacticalMapBlip MakeCrewBlip(EntityUid vehicle, Vector2i tile)
    {
        var icon = CompOrNull<TacticalMapIconComponent>(vehicle)?.Icon ?? DefaultVehicleIcon;
        return new TacticalMapBlip(tile, icon, Color.White, TacticalMapBlipStatus.Alive, null, false);
    }

    private void UpdateVehicleLocators(TimeSpan now)
    {
        if (now < _nextVehicleLocator)
            return;
        _nextVehicleLocator = now + TimeSpan.FromSeconds(0.25);

        var users = EntityQueryEnumerator<ActiveTacticalMapUserComponent, TacticalMapUserComponent>();
        while (users.MoveNext(out var actor, out var active, out var user))
        {
            var source = GetMapPositionSource(actor);
            TacticalMapBlip? marker = null;
            if (source != actor && user.Map is { } grid && _mapGridQuery.TryComp(grid, out var mapGrid) &&
                _transformQuery.TryComp(source, out var hull) && hull.MapUid == Transform(grid).MapUid)
            {
                var tile = EntityManager.System<SharedMapSystem>().CoordinatesToTile(grid, mapGrid, hull.Coordinates);
                marker = MakeCrewBlip(source, tile);
            }

            int? id = marker.HasValue ? source.Id : null;
            if (active.VehicleId == id && active.VehicleBlip == marker)
                continue;

            active.VehicleId = id;
            active.VehicleBlip = marker;
            Dirty(actor, active);
        }
    }
}
