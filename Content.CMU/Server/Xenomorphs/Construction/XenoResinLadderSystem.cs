using Content.Server.CMU14.ZLevels.Core;
using Content.Shared._RMC14.Areas;
using Content.Shared._RMC14.Xenonids.Construction;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.CMU14.Xenomorphs.Construction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;

namespace Content.Server.CMU14.Xenomorphs.Construction;

public sealed partial class XenoResinLadderSystem : EntitySystem
{
    [Dependency] private CMUDeployableZLevelLadderSystem _ladders = default!;
    [Dependency] private SharedXenoHiveSystem _hive = default!;
    [Dependency] private SharedXenoConstructionSystem _construction = default!;
    [Dependency] private AreaSystem _areas = default!;
    [Dependency] private TurfSystem _turf = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ResinLadderPlacementEvent>(OnPlacement);
        SubscribeLocalEvent<XenoResinLadderComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<XenoResinLadderComponent, HiveChangedEvent>(OnHiveChanged);
    }

    private void OnPlacement(ref ResinLadderPlacementEvent args)
    {
        TryGetPlacement(args.Builder, args.Coordinates, null, out _, out args.Refusal);
    }

    private bool TryGetPlacement(EntityUid builder, EntityCoordinates coords, EntityUid? ignore,
        out CMUDeployableZLevelLadderSystem.LadderDeployment deployment, out string? refusal)
    {
        if (!_ladders.TryGetDeployment(coords, out deployment, out refusal, ignore, requireVerticalBuilding: true))
            return false;

        var upper = deployment.UpperGrid;
        if (!_areas.CanResinPopup((upper.Owner, upper.Comp, null), deployment.Tile, builder, false) ||
            _construction.IsNearVehicle(_transform.ToMapCoordinates(deployment.UpperCoordinates)) ||
            _turf.IsTileBlocked(upper.Owner, deployment.Tile, CollisionGroup.Impassable, upper.Comp))
        {
            refusal = Loc.GetString("cmu-zlevel-ladder-deploy-blocked");
            return false;
        }

        return true;
    }

    private void OnMapInit(Entity<XenoResinLadderComponent> ent, ref MapInitEvent args)
    {
        if (!ent.Comp.SpawnPair || HasComp<CMUDeployedZLevelLadderComponent>(ent))
            return;

        if (!TryGetPlacement(ent.Owner, Transform(ent).Coordinates, ent.Owner, out var deployment, out _))
        {
            QueueDel(ent);
            return;
        }

        var upper = SpawnAtPosition(ent.Comp.UpperPrototype, deployment.UpperCoordinates);
        _ladders.LinkResinPair(ent.Owner, upper, deployment);
        _hive.SetSameHive(ent.Owner, upper);
    }

    private void OnHiveChanged(Entity<XenoResinLadderComponent> ent, ref HiveChangedEvent args)
    {
        if (TryComp(ent, out CMUDeployedZLevelLadderComponent? pair) &&
            pair.OtherLadder is { } other && !TerminatingOrDeleted(other))
            _hive.SetSameHive(ent.Owner, other);
    }
}
