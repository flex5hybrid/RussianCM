using Content.Shared._RMC14.Dropship;
using Content.Shared._RMC14.Dropship.Utility.Components;
using Content.Shared._RMC14.Dropship.Utility.Systems;
using Content.Shared._RMC14.Emplacements;
using Content.Shared.CMU14.Dropship.AttachmentPoint;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Foldable;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server.CMU14.Dropship.AttachmentPoint;

/// <summary>
/// Feeds magazines from installed <see cref="GunshipAmmoRackComponent"/>s into empty, deployed hardpoint weapons
/// on the same grid.
/// </summary>
public sealed partial class GunshipHardpointAutoloadSystem : EntitySystem
{
    [Dependency] private SharedRMCEquipmentDeployerSystem _deployers = default!;
    [Dependency] private SharedDropshipSystem _dropship = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedGunSystem _gun = default!;
    [Dependency] private ItemSlotsSystem _itemSlots = default!;
    [Dependency] private MountableWeaponSystem _mountable = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private GunshipAmmoRackSystem _rack = default!;
    [Dependency] private IGameTiming _timing = default!;

    private const string MagazineSlot = "gun_magazine";

    private readonly HashSet<EntityUid> _pending = new();
    private readonly List<EntityUid> _due = new();

    public override void Initialize()
    {
        SubscribeLocalEvent<GunshipHardpointAutoloadComponent, GunShotEvent>(OnGunShot);
        SubscribeLocalEvent<GunshipHardpointAutoloadComponent, EntInsertedIntoContainerMessage>(OnAmmoInserted);
        SubscribeLocalEvent<GunshipHardpointAutoloadComponent, EntRemovedFromContainerMessage>(OnAmmoRemoved);
        SubscribeLocalEvent<GunshipHardpointAutoloadComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<GunshipHardpointAutoloadComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<GunshipDoorGunnerAttachmentComponent, RMCEquipmentDeployedEvent>(OnDeployment);
        SubscribeLocalEvent<GunshipUtilityAttachmentPointComponent, EntInsertedIntoContainerMessage>(OnRackInstalled);
        SubscribeLocalEvent<GunshipAmmoRackComponent, EntInsertedIntoContainerMessage>(OnRackSupplied);
    }

    private void OnGunShot(Entity<GunshipHardpointAutoloadComponent> gun, ref GunShotEvent args)
        => Schedule(gun);

    private void OnAmmoInserted(Entity<GunshipHardpointAutoloadComponent> gun, ref EntInsertedIntoContainerMessage args)
    {
        if (_pending.Contains(gun) && _gun.GetAmmoCount(gun) > 0)
            Cancel(gun);
    }

    private void OnAmmoRemoved(Entity<GunshipHardpointAutoloadComponent> gun, ref EntRemovedFromContainerMessage args)
        => Schedule(gun);

    private void OnMapInit(Entity<GunshipHardpointAutoloadComponent> gun, ref MapInitEvent args)
        => Schedule(gun);

    private void OnShutdown(Entity<GunshipHardpointAutoloadComponent> gun, ref ComponentShutdown args)
        => _pending.Remove(gun);

    private void OnDeployment(Entity<GunshipDoorGunnerAttachmentComponent> box, ref RMCEquipmentDeployedEvent args)
    {
        if (!TryComp(args.Equipment, out WeaponMountComponent? mount) ||
            mount.MountedEntity is not { } weapon || !TryComp(weapon, out GunshipHardpointAutoloadComponent? gun))
            return;

        if (args.Deployed)
            Schedule((weapon, gun));
        else
            Cancel((weapon, gun));
    }

    private void Cancel(Entity<GunshipHardpointAutoloadComponent> gun)
    {
        _pending.Remove(gun);
        gun.Comp.ReloadAt = null;
    }

    private void OnRackInstalled(Entity<GunshipUtilityAttachmentPointComponent> point, ref EntInsertedIntoContainerMessage args)
    {
        if (HasComp<GunshipAmmoRackComponent>(args.Entity))
            WakeDryHardpoints(point);
    }

    private void OnRackSupplied(Entity<GunshipAmmoRackComponent> rack, ref EntInsertedIntoContainerMessage args)
    {
        if (_rack.TryGetInstalledPoint(rack, out var point))
            WakeDryHardpoints(point);
    }

    private void WakeDryHardpoints(EntityUid rackPoint)
    {
        if (!_dropship.TryGetGridDropship(rackPoint, out var ship))
            return;

        var grid = Transform(rackPoint).GridUid;
        foreach (var point in ship.Comp.AttachmentPoints)
        {
            if (!TryGetAttachment(point, grid, out var box) ||
                !TryComp(box, out RMCEquipmentDeployerComponent? deployer) || !deployer.IsDeployed ||
                !TryComp(GetEntity(deployer.DeployEntity), out WeaponMountComponent? mount) ||
                mount.MountedEntity is not { } weapon || !TryComp(weapon, out GunshipHardpointAutoloadComponent? gun))
                continue;

            Schedule((weapon, gun));
        }
    }

    private bool TryGetAttachment(EntityUid point, EntityUid? grid, out EntityUid utility)
    {
        utility = default;
        if (!TryComp(point, out TransformComponent? xform) || xform.GridUid != grid ||
            !_deployers.TryGetContainer(point, out var slot) || slot.ContainedEntities.Count == 0)
            return false;

        utility = slot.ContainedEntities[0];
        return true;
    }

    private void Schedule(Entity<GunshipHardpointAutoloadComponent> gun)
    {
        if (_pending.Contains(gun) || TerminatingOrDeleted(gun) || !IsDryDeployedWeapon(gun, out _))
            return;

        gun.Comp.ReloadAt ??= _timing.CurTime + gun.Comp.ReloadDelay;
        _pending.Add(gun);
    }

    public override void Update(float frameTime)
    {
        _due.Clear();
        foreach (var gun in _pending)
        {
            if (!MetaData(gun).EntityPaused && Comp<GunshipHardpointAutoloadComponent>(gun).ReloadAt <= _timing.CurTime)
                _due.Add(gun);
        }

        foreach (var gun in _due)
        {
            // A failed attempt sleeps until deployment, magazine removal or fresh supplies.
            TryAutoload(gun);
            Cancel((gun, Comp<GunshipHardpointAutoloadComponent>(gun)));
        }
    }

    /// <summary>
    /// Reloads a deployed, empty hardpoint weapon from an ammunition rack installed on the same grid.
    /// </summary>
    /// <returns>True if the weapon was reloaded.</returns>
    public bool TryAutoload(EntityUid gun)
    {
        if (!IsDryDeployedWeapon(gun, out var mount)
            || Transform(mount).GridUid is not { } grid)
        {
            return false;
        }

        if (!_dropship.TryGetGridDropship(mount, out var ship))
            return false;

        foreach (var point in ship.Comp.AttachmentPoints)
        {
            if (!HasComp<GunshipUtilityAttachmentPointComponent>(point) || !TryGetAttachment(point, grid, out var rack) ||
                !HasComp<GunshipAmmoRackComponent>(rack) ||
                !TryComp(rack, out StorageComponent? storage))
                continue;

            foreach (var ammo in storage.Container.ContainedEntities)
            {
                // Loading moves the ammo out of this container, so stop enumerating it right away.
                if (!TryLoad(gun, ammo))
                    continue;

                var ammoLayer = TryComp(mount, out FoldableComponent? foldable) && foldable.IsFolded
                    ? WeaponMountComponentVisualLayers.FoldedAmmo
                    : WeaponMountComponentVisualLayers.MountedAmmo;
                _appearance.SetData(mount, ammoLayer, true);
                _popup.PopupEntity(Loc.GetString("cmu-gunship-autoload-reloaded", ("weapon", mount)), mount, PopupType.Small);
                return true;
            }
        }

        return false;
    }

    private bool IsDryDeployedWeapon(EntityUid gun, out EntityUid mount)
    {
        mount = default;
        if (!_mountable.TryGetWeaponMount(gun, out var mounted)
            || _container.IsEntityInContainer(mounted.Value)
            || _gun.GetAmmoCount(gun) > 0)
        {
            return false;
        }

        mount = mounted.Value;
        return true;
    }

    private bool TryLoad(EntityUid gun, EntityUid ammo)
    {
        if (TryComp(gun, out ItemSlotsComponent? slots) && _itemSlots.TryGetSlot((gun, slots), MagazineSlot, out var slot))
        {
            if (_gun.GetAmmoCount(ammo) <= 0 || !_itemSlots.CanInsert(gun, slot, ammo, null, swap: true))
                return false;

            // Weapons that keep their spent magazine drop it at the mount.
            if (slot.HasItem && !_itemSlots.TryEject(gun, slot, null, out _))
                return false;

            return _itemSlots.TryInsert(gun, slot, ammo, null);
        }

        return TryComp(gun, out BallisticAmmoProviderComponent? ballistic)
            && _gun.CanInsertBallistic((gun, ballistic), ammo)
            && _gun.TryBallisticInsert((gun, ballistic), ammo, null);
    }
}
