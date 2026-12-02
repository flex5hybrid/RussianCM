using Content.Shared._RMC14.Attachable.Events;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Popups;
using Content.Shared.Power.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Network;

namespace Content.Shared.CMU14.Weapons.Ranged.ChargePack;

/// <summary>
/// Power-cell magazines (the A-M36 charge packs): the recycler barrel refunds charge, and disposable packs refuse
/// to go into a recharger.
/// </summary>
public sealed partial class CMUChargePackSystem : EntitySystem
{
    [Dependency] private SharedBatterySystem _battery = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private const string MagazineSlot = "gun_magazine";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUChargePackRecyclerComponent, AttachableRelayedEvent<GunShotEvent>>(OnRecyclerShot);
        SubscribeLocalEvent<CMUNonRechargeableComponent, ItemSlotInsertAttemptEvent>(OnNonRechargeableInsert);
    }

    private void OnRecyclerShot(Entity<CMUChargePackRecyclerComponent> ent, ref AttachableRelayedEvent<GunShotEvent> args)
    {
        // Battery charge isn't predicted; the server counts and refunds.
        if (_net.IsClient || ent.Comp.ShotsPerRefund <= 0)
            return;

        ent.Comp.Counter += args.Args.Ammo.Count;
        if (ent.Comp.Counter < ent.Comp.ShotsPerRefund)
            return;

        var refunds = ent.Comp.Counter / ent.Comp.ShotsPerRefund;
        ent.Comp.Counter %= ent.Comp.ShotsPerRefund;
        if (!_container.TryGetContainer(args.Holder, MagazineSlot, out var slot) ||
            slot.ContainedEntities.Count == 0)
        {
            return;
        }

        var cell = slot.ContainedEntities[0];
        if (!TryComp(cell, out BatteryAmmoProviderComponent? provider) || !HasComp<BatteryComponent>(cell))
            return;

        _battery.ChangeCharge(cell, provider.FireCost * ent.Comp.Refund * refunds);
    }

    private void OnNonRechargeableInsert(Entity<CMUNonRechargeableComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (args.Cancelled || !HasComp<ChargerComponent>(args.SlotEntity))
            return;

        args.Cancelled = true;
        if (args.User is { } user)
            _popup.PopupClient(Loc.GetString(ent.Comp.Popup), args.SlotEntity, user);
    }
}
