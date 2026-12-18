using System.Numerics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared.CMU14.Placement;

public sealed partial class CMUFreePlacementSystem : EntitySystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    /// <summary>Keeps the entity inside its own tile, so its anchored cell never changes.</summary>
    private const float MaxOffset = 0.49f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUFreePlacementComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CMUFreePlacementComponent, AfterAutoHandleStateEvent>(OnAfterState);
        SubscribeLocalEvent<CMUFreePlacementComponent, AnchorStateChangedEvent>(OnAnchorChanged);
    }

    private void OnStartup(Entity<CMUFreePlacementComponent> ent, ref ComponentStartup args)
    {
        Apply(ent);
    }

    private void OnAfterState(Entity<CMUFreePlacementComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        Apply(ent);
    }

    private void OnAnchorChanged(Entity<CMUFreePlacementComponent> ent, ref AnchorStateChangedEvent args)
    {
        // Snapping while the entity loads also unanchors it for a moment; only a real unanchor (wrench, folding)
        // forgets the offset, so it is centred the next time it is anchored.
        if (args.Anchored || LifeStage(ent) < EntityLifeStage.Initialized || ent.Comp.Offset == Vector2.Zero)
            return;

        ent.Comp.Offset = Vector2.Zero;
        Dirty(ent);
    }

    /// <summary>
    /// Sets the offset from where the entity was placed (relative to its grid) and moves it there.
    /// </summary>
    public void SetFromPlacement(Entity<CMUFreePlacementComponent> ent, EntityCoordinates placed)
    {
        var xform = Transform(ent);
        if (!xform.Anchored || xform.GridUid is not { } gridUid || !TryComp(gridUid, out MapGridComponent? grid))
            return;

        var local = _transform.ToCoordinates((gridUid, Transform(gridUid)), _transform.ToMapCoordinates(placed)).Position;
        var tile = _map.LocalToTile(gridUid, grid, xform.Coordinates);
        var center = _map.TileCenterToVector((gridUid, grid), tile);
        var offset = Vector2.Clamp(local - center, new Vector2(-MaxOffset), new Vector2(MaxOffset));

        ent.Comp.Offset = offset;
        Dirty(ent);
        Apply(ent);
    }

    private void Apply(Entity<CMUFreePlacementComponent> ent)
    {
        if (ent.Comp.Offset == Vector2.Zero)
            return;

        var xform = Transform(ent);
        if (!xform.Anchored || xform.GridUid is not { } gridUid || xform.ParentUid != gridUid ||
            !TryComp(gridUid, out MapGridComponent? grid))
        {
            return;
        }

        var tile = _map.LocalToTile(gridUid, grid, xform.Coordinates);
        var offset = Vector2.Clamp(ent.Comp.Offset, new Vector2(-MaxOffset), new Vector2(MaxOffset));
        var target = _map.TileCenterToVector((gridUid, grid), tile) + offset;
        if (xform.LocalPosition.EqualsApprox(target))
            return;

        // Same tile, so it stays anchored to the same cell.
        _transform.SetCoordinates((ent, xform, MetaData(ent)), new EntityCoordinates(gridUid, target), unanchor: false);
    }
}
