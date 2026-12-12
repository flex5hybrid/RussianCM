using System.Linq;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Hands;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.Containers;

namespace Content.Server.Radio.EntitySystems;

public sealed partial class HeadsetSystem
{
    [Dependency] private PortableRadioSystem _portables = default!;
    [Dependency] private InventorySystem _inventory = default!;

    public void IssuePersonalRadio(EntityUid user)
    {
        if (!_portables.TryHeadphones(user, out var ears) || _portables.TryGetActiveRadio(user, out _)
            || !TryComp(ears.Owner, out EncryptionKeyHolderComponent? source)
            || source.KeyContainer.ContainedEntities.Count == 0)
            return;

        // Move the existing job keys. Never duplicate a key or add a faction channel.
        var radio = Spawn("RuCMIssuedPortableRadio", Transform(user).Coordinates);
        var target = Comp<EncryptionKeyHolderComponent>(radio);
        target.KeySlots = source.KeySlots;
        target.KeysUnlocked = source.KeysUnlocked;
        var containers = EntityManager.System<Robust.Shared.Containers.SharedContainerSystem>();
        foreach (var key in source.KeyContainer.ContainedEntities.ToArray())
            containers.Insert(key, target.KeyContainer);
        if (!_portables.MountOnWearer(user, radio))
            EntityManager.System<Content.Shared.Hands.EntitySystems.SharedHandsSystem>().PickupOrDrop(user, radio);
    }

    private void InitializePortableRadios()
    {
        SubscribeLocalEvent<PortableRadioComponent, GotEquippedHandEvent>(OnTaken);
        SubscribeLocalEvent<PortableRadioComponent, GotUnequippedHandEvent>(OnDropped);
        SubscribeLocalEvent<PortableRadioMountComponent, EntInsertedIntoContainerMessage>(OnRadioClipped);
        SubscribeLocalEvent<PortableRadioMountComponent, EntRemovedFromContainerMessage>(OnRadioUnclipped);
        SubscribeLocalEvent<PortableRadioMountComponent, GotEquippedEvent>(OnArmorEquipped);
        SubscribeLocalEvent<PortableRadioMountComponent, GotUnequippedEvent>(OnArmorUnequipped);
        SubscribeLocalEvent<WearingHeadsetComponent, GetDefaultRadioChannelEvent>(OnPortableDefaultChannel);
    }

    private void OnRadioClipped(Entity<PortableRadioMountComponent> armor, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID == PortableRadioSystem.Mount && _portables.GetWearer(args.Entity) is { } wearer)
            RaiseClipEquip(wearer, args.Entity, equipped: true);
    }

    private void OnRadioUnclipped(Entity<PortableRadioMountComponent> armor, ref EntRemovedFromContainerMessage args)
    {
        if (args.Container.ID != PortableRadioSystem.Mount)
            return;

        var wearer = Transform(armor).ParentUid;
        if (_inventory.TryGetSlotEntity(wearer, PortableRadioSystem.ArmorSlot, out var worn) && worn == armor.Owner)
            RaiseClipEquip(wearer, args.Entity, equipped: false);
    }

    private void OnArmorEquipped(Entity<PortableRadioMountComponent> armor, ref GotEquippedEvent args)
    {
        if (args.Slot == PortableRadioSystem.ArmorSlot && _portables.GetMountedRadio(armor) is { } radio)
            RaiseClipEquip(args.EquipTarget, radio, equipped: true);
    }

    private void OnArmorUnequipped(Entity<PortableRadioMountComponent> armor, ref GotUnequippedEvent args)
    {
        if (args.Slot == PortableRadioSystem.ArmorSlot && _portables.GetMountedRadio(armor) is { } radio)
            RaiseClipEquip(args.EquipTarget, radio, equipped: false);
    }

    private void OnTaken(Entity<PortableRadioComponent> radio, ref GotEquippedHandEvent args) =>
        RaiseClipEquip(args.User, radio, true);

    private void OnDropped(Entity<PortableRadioComponent> radio, ref GotUnequippedHandEvent args) =>
        RaiseClipEquip(args.User, radio, false);

    private void RaiseClipEquip(EntityUid wearer, EntityUid radio, bool equipped)
    {
        if (!TryComp(radio, out HeadsetComponent? headset))
            return;
        headset.IsEquipped = equipped;
        Dirty(radio, headset);
        if (equipped)
            UpdateRadioChannels(radio, headset);
        else
            RemComp<ActiveRadioComponent>(radio);
        RefreshWearingRadio(wearer);
    }

    private void RefreshWearingRadio(EntityUid wearer, EntityUid? fallback = null)
    {
        EntityUid? radio = null;
        foreach (var candidate in _portables.EnumeratePersonalRadios(wearer))
        {
            if (!IsActive(candidate) || HasComp<ActiveHeadphonesComponent>(candidate))
                continue;
            radio = candidate;
            break;
        }
        if (radio == null && IsActive(fallback) && !HasComp<ActiveHeadphonesComponent>(fallback))
            radio = fallback;
        if (radio is not { } selected)
        {
            if (HasComp<WearingHeadsetComponent>(wearer))
                RemComp<WearingHeadsetComponent>(wearer);
            return;
        }

        var wearing = EnsureComp<WearingHeadsetComponent>(wearer);
        if (wearing.Headset != selected)
        {
            wearing.Headset = selected;
            Dirty(wearer, wearing);
        }

        bool IsActive(EntityUid? item) => item is { } candidate && _portables.GetWearer(candidate) == wearer
            && TryComp(candidate, out HeadsetComponent? headset) && headset.Enabled && headset.IsEquipped;
    }

    private void OnPortableDefaultChannel(Entity<WearingHeadsetComponent> wearer, ref GetDefaultRadioChannelEvent args)
    {
        if (_portables.TryGetActiveRadio(wearer, out var radio) && HasComp<PortableRadioComponent>(radio)
            && TryComp(radio, out EncryptionKeyHolderComponent? keys))
        {
            var channel = _portables.GetChannel(radio, keys);
            if (channel.Length != 0)
                args.Channel = channel;
        }
    }
}
