using System.Numerics;
using Content.Shared.Construction;
using Content.Shared.Construction.Conditions;
using JetBrains.Annotations;
using Robust.Shared.Map;

namespace Content.Shared.CMU14.ZLevelBuilding;

/// <summary>
/// Asks whether a stair may connect to its destination on <see cref="Map"/>. The server answers it from the dig-down
/// policy (CVar and game preset). Nothing answers it on the client, so construction ghosts stay permissive and
/// the server decides when the build starts and again when it completes.
/// </summary>
[ByRefEvent]
public struct ZStairPlacementQueryEvent
{
    public readonly EntityUid Map;

    /// <summary>The map position of the stair.</summary>
    public readonly Vector2 WorldPos;

    public readonly bool Up;
    public bool Allowed = true;

    public ZStairPlacementQueryEvent(EntityUid map, Vector2 worldPos, bool up)
    {
        Map = map;
        WorldPos = worldPos;
        Up = up;
    }
}

/// <summary>
/// Checks the destination before materials are spent and again at completion.
/// </summary>
[UsedImplicitly]
[DataDefinition]
public partial class ZStairPlacementAllowed : IConstructionCondition
{
    [DataField]
    public bool Up;

    public bool RecheckOnCompletion => true;

    public bool Condition(EntityUid user, EntityCoordinates location, Direction direction)
    {
        var entMan = IoCManager.Resolve<IEntityManager>();

        // location.EntityId is the grid (or map) the ghost is over; walk to its map.
        if (!entMan.TryGetComponent(location.EntityId, out TransformComponent? xform) || xform.MapUid is not { } mapUid)
            return true; // can't resolve the map - don't block.

        var worldPos = entMan.System<SharedTransformSystem>().ToMapCoordinates(location).Position;
        var ev = new ZStairPlacementQueryEvent(mapUid, worldPos, Up);
        entMan.EventBus.RaiseEvent(EventSource.Local, ref ev);
        return ev.Allowed;
    }

    public ConstructionGuideEntry GenerateGuideEntry()
    {
        return new ConstructionGuideEntry
        {
            Localization = Up ? "cmu-construction-step-condition-zstair-up-allowed" : "cmu-construction-step-condition-zdig-down-allowed",
        };
    }
}

/// <summary>Down-stair condition used by existing recipes.</summary>
[UsedImplicitly, DataDefinition]
public sealed partial class ZDigDownAllowed : ZStairPlacementAllowed;
