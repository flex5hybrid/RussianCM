using Content.Shared.CMU14.Placement;
using Robust.Shared.Placement;

namespace Content.Server.CMU14.Placement;

/// <summary>
/// Spawning an entity anchors it at the tile centre before anything else sees it, so the spot it was placed at is
/// read back from the placement event (spawn panel and the spawn command).
/// </summary>
public sealed partial class CMUFreePlacementPlacementSystem : EntitySystem
{
    [Dependency] private CMUFreePlacementSystem _freePlacement = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PlacementEntityEvent>(OnPlacement);
    }

    private void OnPlacement(PlacementEntityEvent args)
    {
        if (args.PlacementEventAction != PlacementEventAction.Create)
            return;

        foreach (var (entity, coordinates) in args.Entities)
        {
            if (TryComp(entity, out CMUFreePlacementComponent? free))
                _freePlacement.SetFromPlacement((entity, free), coordinates);
        }
    }
}
