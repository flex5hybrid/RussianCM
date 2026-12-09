using Content.Shared.CMU14.Xenomorphs.Construction;
using Content.Shared.CMU14.Xenos;
using Content.Shared.CMU14.ZLevelBuilding;
using Content.Shared.Maps;
using Robust.Shared.Prototypes;
using Robust.Shared.Map;

namespace Content.Shared._RMC14.Xenonids.Construction;

public sealed partial class SharedXenoConstructionSystem
{
    private string? GetVerticalConstructionRefusal(EntityUid builder, EntityCoordinates target, EntityPrototype prototype)
    {
        if (prototype.HasComp<XenoResinLadderComponent>(_compFactory))
        {
            var query = new ResinLadderPlacementEvent(builder, target);
            RaiseLocalEvent(ref query);
            return query.Refusal;
        }

        if (prototype.HasComp<ResinFloorPatchComponent>(_compFactory))
        {
            if (!new ZBuildAllowed().Condition(builder, target, Direction.South))
                return Loc.GetString("construction-step-condition-au14-zbuild-allowed");
            if (!new ZFloorWouldBeSupported().Condition(builder, target, Direction.South))
                return Loc.GetString("cmu-construction-step-condition-zfloor-would-be-supported");
        }

        return null;
    }

    // multi-z roofs and grates are flagged isSpace so they share the map's outdoor air, not because they're void.
    // breakIgnoresVacuum is the flag that marks exactly those tiles, so treat them as real floor for resin (BUG-778)
    private bool IsSpaceForConstruction(TileRef tile)
    {
        if (!_turf.IsSpace(tile))
            return false;

        return tile.Tile.IsEmpty || !_turf.GetContentTileDefinition(tile).BreakIgnoresVacuum;
    }

    // Scab resin crusts over lava as well as holes; the lava tile counts it as cover, like a catwalk.
    private bool IsLavaForConstruction(TileRef tile)
    {
        return !tile.Tile.IsEmpty && _turf.GetContentTileDefinition(tile).CMULava != null;
    }
}
