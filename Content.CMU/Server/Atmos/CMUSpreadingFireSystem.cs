using Content.Server.Atmos.Components;
using Content.Shared.CCVar;
using Content.Shared._RMC14.Atmos;
using Content.Shared._RMC14.Map;
using Content.Shared._RMC14.Sprite;
using Content.Shared.CMU14.Atmos;
using Content.Shared.CMU14.Fire;
using Content.Shared.CMU14.ZLevels.Core.EntitySystems;
using Content.Shared.Doors.Components;
using Content.Shared.Maps;
using Content.Shared.Tag;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Atmos;

/// <summary>
/// Drives AU14 tile fire creep: opted-in fires periodically ignite an adjacent tile, so a burn creeps
/// outward from where it was sprayed instead of sitting still until it decays. Spread
/// never overwrites an existing fire and stops at walls, structures,
/// <see cref="BlockTileFireComponent"/> blockers, and anything atmos seals:
/// a closed door or wide-door seal companion is as opaque to fire as to air.
///
/// Depth comes from <see cref="CMUSpreadingFireComponent"/> when the prototype carries it
/// or otherwise from <see cref="CCVars.CMUFireSpreadDepth"/>. Only fires carrying
/// <see cref="CMUAllowFireSpreadComponent"/> may spread, including when a prototype
/// supplies its own depth. 0 on the cvar leaves default-depth fires still.
/// </summary>
public sealed partial class CMUSpreadingFireSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private RMCMapSystem _rmcMap = default!;
    [Dependency] private TagSystem _tag = default!;
    [Dependency] private CMUSharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedRMCFlammableSystem _flammable = default!;
    [Dependency] private SharedRMCSpriteSystem _sprites = default!;

    private static readonly EntProtoId WarningPrototype = "CMUFireSpreadWarning";
    private static readonly EntProtoId ObjectSpreadFire = "AU14SpreadTileFire";
    public static readonly TimeSpan WarningDuration = TimeSpan.FromSeconds(1.5);

    private static readonly ProtoId<TagPrototype> StructureTag = "Structure";
    private static readonly ProtoId<TagPrototype> WallTag = "Wall";

    private static readonly Direction[] Directions =
    [
        Direction.North,
        Direction.East,
        Direction.South,
        Direction.West,
    ];

    private EntityQuery<BlockTileFireComponent> _blockQuery;
    private EntityQuery<DoorComponent> _doorQuery;
    private EntityQuery<TileFireComponent> _tileFireQuery;

    public override void Initialize()
    {
        _blockQuery = GetEntityQuery<BlockTileFireComponent>();
        _doorQuery = GetEntityQuery<DoorComponent>();
        _tileFireQuery = GetEntityQuery<TileFireComponent>();

        SubscribeLocalEvent<CMUSpreadingFireComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<CMUSpreadingFireComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.NextSpread = _timing.CurTime + ent.Comp.SpreadEvery;
    }

    public override void Update(float frameTime)
    {
        var time = _timing.CurTime;
        var depth = _config.GetCVar(CCVars.CMUFireSpreadDepth);
        var query = EntityQueryEnumerator<TileFireComponent>();
        while (query.MoveNext(out var uid, out var fire))
        {
            if (TerminatingOrDeleted(uid)
                || IsPaused(uid))
                continue;

            if (!HasComp<CMUAllowFireSpreadComponent>(uid))
                continue;

            if (!TryComp(uid, out CMUSpreadingFireComponent? spread))
            {
                if (depth <= 0)
                    continue;

                spread = EnsureComp<CMUSpreadingFireComponent>(uid);
                spread.Depth = depth;
                spread.NextSpread = time + spread.SpreadEvery;
                continue;
            }

            var igniteAt = time + WarningDuration;
            if (igniteAt < spread.NextSpread)
                continue;

            // Reserve the destination ahead of the usual ignition tick. After a late update,
            // always leave enough time for players to see the warning.
            spread.NextSpread = igniteAt + spread.SpreadEvery;
            if (spread.Depth <= 1 || fire.Id == null || fire.SpawnedAt + fire.Duration <= igniteAt)
                continue;

            var coordinates = Transform(uid).Coordinates;
            var start = _random.Next(0, Directions.Length);
            for (var i = 0; i < Directions.Length; i++)
            {
                var target = coordinates.Offset(Directions[(start + i) % Directions.Length].ToVec());
                if (TryWarn(uid, target, igniteAt))
                    break;
            }
        }

        // Creating the child can now safely add another TileFire component.
        UpdateWarnings(time);
    }

    private void UpdateWarnings(TimeSpan time)
    {
        var warnings = EntityQueryEnumerator<CMUFireSpreadWarningComponent, TransformComponent>();
        while (warnings.MoveNext(out var marker, out var warning, out var xform))
        {
            if (EntityManager.IsQueuedForDeletion(marker))
                continue;

            var source = warning.Source;
            if (TerminatingOrDeleted(source) || EntityManager.IsQueuedForDeletion(source) || !xform.Anchored ||
                (time >= warning.IgniteAt && !CanBurn(xform.Coordinates, marker)))
            {
                QueueDel(marker);
                continue;
            }

            var target = xform.Coordinates;
            if (TryComp(source, out TileFireComponent? parent))
            {
                if (!HasComp<CMUAllowFireSpreadComponent>(source) ||
                    !TryComp(source, out CMUSpreadingFireComponent? spread) || spread.Depth <= 1 ||
                    parent.Id is not { } proto || parent.SpawnedAt + parent.Duration <= warning.IgniteAt)
                {
                    QueueDel(marker);
                    continue;
                }

                if (time < warning.IgniteAt)
                    continue;

                var child = SpawnAtPosition(proto, target);
                _flammable.MatchTileFire((child, Comp<TileFireComponent>(child)), (source, parent));
                var childSpread = EnsureComp<CMUSpreadingFireComponent>(child);
                childSpread.Depth = spread.Depth - 1;
                childSpread.NextSpread = time + childSpread.SpreadEvery;
            }
            else if (TryComp(source, out FlamabilityComponent? burning) && burning.OnFire)
            {
                if (time < warning.IgniteAt)
                    continue;

                SpawnAtPosition(ObjectSpreadFire, target);
            }

            QueueDel(marker);
        }
    }

    public bool TryWarn(EntityUid source, EntityCoordinates target, TimeSpan igniteAt)
    {
        if (!_zLevels.TryProjectToGround(target, out var ground) || !CanBurn(ground))
            return false;

        var uid = SpawnAtPosition(WarningPrototype, ground);
        var warning = Comp<CMUFireSpreadWarningComponent>(uid);
        warning.Source = source;
        warning.IgniteAt = igniteAt;
        var color = TryComp(source, out CMUFireTierComponent? tier) ? tier.Color
            : TryComp(source, out RMCIgniteOnCollideComponent? ignite) ? ignite.BurnColor
            : Color.Orange; // The burning-object overlay.
        _sprites.SetColor(uid, color);
        return true;
    }

    private bool CanBurn(EntityCoordinates target, EntityUid? ownWarning = null)
    {
        if (!_rmcMap.TryGetTileDef(target, out var tile) ||
            tile.ID == ContentTileDefinition.SpaceID)
            return false;

        var anchored = _rmcMap.GetAnchoredEntitiesEnumerator(target);
        while (anchored.MoveNext(out var ent))
        {
            if (_tileFireQuery.HasComp(ent)
                || _blockQuery.HasComp(ent)
                || (ent != ownWarning && HasComp<CMUFireSpreadWarningComponent>(ent)))
                return false;

            if (TryComp(ent, out AirtightComponent? airtight)
                && airtight.AirBlocked)
                return false;

            if (_tag.HasAnyTag(ent, StructureTag, WallTag)
                && !_doorQuery.HasComp(ent))
                return false;
        }

        return true;
    }
}
