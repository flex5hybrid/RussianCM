using Content.Shared.Maps;
using Content.Shared.Movement.Systems;
using Content.Shared.Whitelist;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.Shared.CMU14.CharonsCrucible;

/// <summary>Lava tile lookups, and the slowdown of <see cref="CMUInLavaComponent"/>.</summary>
public sealed partial class CMUInLavaSystem : EntitySystem
{
    [Dependency] private ITileDefinitionManager _tileDefs = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private MovementSpeedModifierSystem _speed = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUInLavaComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CMUInLavaComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CMUInLavaComponent, AfterAutoHandleStateEvent>(OnHandleState);
        SubscribeLocalEvent<CMUInLavaComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);

        InitializeFloorTiles();
    }

    private void OnStartup(Entity<CMUInLavaComponent> ent, ref ComponentStartup args)
    {
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnShutdown(Entity<CMUInLavaComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent))
            _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnHandleState(Entity<CMUInLavaComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    private void OnRefreshSpeed(Entity<CMUInLavaComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedModifier, ent.Comp.SpeedModifier);
    }

    public void SetSpeedModifier(Entity<CMUInLavaComponent> ent, float modifier)
    {
        if (MathHelper.CloseTo(ent.Comp.SpeedModifier, modifier))
            return;

        ent.Comp.SpeedModifier = modifier;
        Dirty(ent);
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }

    /// <summary>
    ///     The uncovered lava tile under an entity standing directly on a grid (not carried, buckled into
    ///     something on another parent, or anchored).
    /// </summary>
    public bool TryGetLavaUnder(EntityUid uid, out CMULavaTile lava, out (EntityUid Grid, Vector2i Tile) position)
    {
        lava = default!;
        position = default;

        var xform = Transform(uid);
        if (xform.Anchored ||
            xform.GridUid is not { } grid ||
            xform.ParentUid != grid ||
            !TryComp(grid, out MapGridComponent? gridComp))
        {
            return false;
        }

        var tile = _map.LocalToTile(grid, gridComp, xform.Coordinates);
        if (!TryGetLava((grid, gridComp), tile, out lava))
            return false;

        position = (grid, tile);
        return true;
    }

    /// <summary>The lava at a grid tile, unless something covering it (a catwalk) is anchored there.</summary>
    public bool TryGetLava(Entity<MapGridComponent> grid, Vector2i tile, out CMULavaTile lava)
    {
        lava = default!;
        if (!_map.TryGetTileRef(grid, grid.Comp, tile, out var tileRef) ||
            !_tileDefs.TryGetDefinition(tileRef.Tile.TypeId, out var def) ||
            def is not ContentTileDefinition { CMULava: { } found })
        {
            return false;
        }

        if (found.Cover != null)
        {
            var anchored = _map.GetAnchoredEntities(grid, grid.Comp, tile);
            while (anchored.MoveNext(out var covering))
            {
                if (_whitelist.IsWhitelistPass(found.Cover, covering.Value))
                    return false;
            }
        }

        lava = found;
        return true;
    }
}
