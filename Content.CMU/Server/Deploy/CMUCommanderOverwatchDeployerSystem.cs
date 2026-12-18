using Content.Shared._RMC14.Marines;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Deploy;

[RegisterComponent]
public sealed partial class CMUCommanderOverwatchDeployerComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Console;

    [DataField(required: true)]
    public EntProtoId OpforConsole;
}

public sealed partial class CMUCommanderOverwatchDeployerSystem : EntitySystem
{
    [Dependency] private AnchorableSystem _anchorable = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCommanderOverwatchDeployerComponent, AfterInteractEvent>(OnAfterInteract);
    }

    private void OnAfterInteract(Entity<CMUCommanderOverwatchDeployerComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || EntityManager.IsQueuedForDeletion(ent.Owner) ||
            !_hands.IsHolding(args.User, ent.Owner))
        {
            return;
        }

        args.Handled = true;
        var console = CompOrNull<MarineComponent>(args.User)?.Faction == "opfor" ? ent.Comp.OpforConsole : ent.Comp.Console;

        if (!_turf.TryGetTileRef(args.ClickLocation, out var tile) || tile.Value.Tile.IsEmpty ||
            !TryComp(tile.Value.GridUid, out MapGridComponent? grid) ||
            !ProtoMan.TryIndex(console, out var prototype) ||
            !prototype.TryGetComponent(out FixturesComponent? fixtures, EntityManager.ComponentFactory))
        {
            _popup.PopupEntity(Loc.GetString("cmu-commander-overwatch-needs-floor"), ent, args.User);
            return;
        }

        // Overwatch consoles use non-hard fixtures but still need a clear place to deploy.
        var (layer, mask) = (0, 0);
        foreach (var fixture in fixtures.Fixtures.Values)
        {
            layer |= fixture.CollisionLayer;
            mask |= fixture.CollisionMask;
        }

        if (!_anchorable.TileFree((tile.Value.GridUid, grid), tile.Value.GridIndices, layer, mask))
        {
            _popup.PopupEntity(Loc.GetString("cmu-commander-overwatch-tile-blocked"), ent, args.User);
            return;
        }

        var position = _map.GridTileToLocal(tile.Value.GridUid, grid, tile.Value.GridIndices);
        var structure = SpawnAttachedTo(console, position);
        if (!Transform(structure).Anchored && !_transform.AnchorEntity(structure, tile.Value))
        {
            QueueDel(structure);
            _popup.PopupEntity(Loc.GetString("cmu-commander-overwatch-tile-blocked"), ent, args.User);
            return;
        }

        QueueDel(ent.Owner);
    }
}
