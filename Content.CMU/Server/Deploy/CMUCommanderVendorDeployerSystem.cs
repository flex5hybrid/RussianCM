using Content.Server.CMU14.Round;
using Content.Server.GameTicking;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Popups;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Deploy;

[RegisterComponent]
public sealed partial class CMUCommanderVendorDeployerComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Vendor;

    [DataField]
    public EntProtoId? InsurgencyVendor;
}

public sealed partial class CMUCommanderVendorDeployerSystem : EntitySystem
{
    [Dependency] private GameTicker _ticker = default!;
    [Dependency] private AuRoundSystem _round = default!;

    [Dependency] private AnchorableSystem _anchorable = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private TurfSystem _turf = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUCommanderVendorDeployerComponent, AfterInteractEvent>(OnAfterInteract);
    }

    private void OnAfterInteract(Entity<CMUCommanderVendorDeployerComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || EntityManager.IsQueuedForDeletion(ent.Owner) ||
            !_hands.IsHolding(args.User, ent.Owner))
        {
            return;
        }

        args.Handled = true;
        var preset = _ticker.CurrentPreset?.ID ?? _ticker.Preset?.ID ?? _round.SelectedPreset?.ID;
        var vendor = preset == "Insurgency" ? ent.Comp.InsurgencyVendor ?? ent.Comp.Vendor : ent.Comp.Vendor;
        if (!_turf.TryGetTileRef(args.ClickLocation, out var tile) || tile.Value.Tile.IsEmpty ||
            !TryComp(tile.Value.GridUid, out MapGridComponent? grid) ||
            !ProtoMan.TryIndex(vendor, out var prototype) ||
            !prototype.TryGetComponent(out FixturesComponent? fixtures, EntityManager.ComponentFactory))
        {
            _popup.PopupEntity(Loc.GetString("cmu-commander-vendor-needs-floor"), ent, args.User);
            return;
        }

        // Use the rack's collision shape against anchored obstructions, as flatpacks do.
        var (layer, mask) = SharedPhysicsSystem.GetHardCollision(fixtures);
        if (!_anchorable.TileFree((tile.Value.GridUid, grid), tile.Value.GridIndices, layer, mask))
        {
            _popup.PopupEntity(Loc.GetString("cmu-commander-vendor-tile-blocked"), ent, args.User);
            return;
        }

        var position = _map.GridTileToLocal(tile.Value.GridUid, grid, tile.Value.GridIndices);
        var rack = SpawnAttachedTo(vendor, position);
        if (!Transform(rack).Anchored && !_transform.AnchorEntity(rack, tile.Value))
        {
            QueueDel(rack);
            _popup.PopupEntity(Loc.GetString("cmu-commander-vendor-tile-blocked"), ent, args.User);
            return;
        }

        QueueDel(ent.Owner);
    }
}
