using System.Linq;
using Content.Shared._RMC14.Armor;
using Content.Shared.Armor;
using Content.Shared.Chat;
using Content.Shared.Clothing.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Shared._RuCM.VoiceChat;

public sealed partial class PortableRadioSystem : EntitySystem
{
    public const string ArmorSlot = "outerClothing";
    public const string Mount = "rucm-radio-mount";

    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ActiveHeadphonesComponent, GetVerbsEvent<AlternativeVerb>>(OnHeadphones);
        SubscribeLocalEvent<ArmorComponent, InteractUsingEvent>(OnUseOnArmor);
        SubscribeLocalEvent<CMArmorComponent, InteractUsingEvent>(OnUseOnCMArmor);
        SubscribeLocalEvent<PortableRadioMountComponent, GetVerbsEvent<AlternativeVerb>>(OnArmorVerbs);
        SubscribeLocalEvent<PortableRadioComponent, GetVerbsEvent<AlternativeVerb>>(OnRadioVerbs);
    }

    public bool TryHeadphones(EntityUid user, out Entity<ActiveHeadphonesComponent> headphones)
    {
        headphones = default;
        if ((!_inventory.TryGetSlotEntity(user, "ears", out var ears)
                || !TryComp(ears, out ActiveHeadphonesComponent? active))
            && (!_inventory.TryGetSlotEntity(user, "ears2", out ears)
                || !TryComp(ears, out active)))
            return false;
        headphones = (ears!.Value, active!);
        return true;
    }

    private void OnHeadphones(Entity<ActiveHeadphonesComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !TryHeadphones(user, out var worn) || worn.Owner != ent.Owner
            || !TryGetActiveRadio(user, out _))
            return;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(ent.Comp.Linked ? "rucm-unlink" : "rucm-link"),
            Act = () =>
            {
                ent.Comp.Linked = !ent.Comp.Linked;
                Dirty(ent);
            },
        });
    }

    public EntityUid? GetMountedRadio(EntityUid armor)
    {
        return _containers.TryGetContainer(armor, Mount, out var container) && container.ContainedEntities.Count > 0
            ? container.ContainedEntities[0]
            : null;
    }

    public EntityUid? GetMountedRadioForWearer(EntityUid wearer) =>
        _inventory.TryGetSlotEntity(wearer, ArmorSlot, out var armor) ? GetMountedRadio(armor.Value) : null;

    public IEnumerable<EntityUid> EnumeratePersonalRadios(EntityUid wearer)
    {
        if (GetMountedRadioForWearer(wearer) is { } mounted)
            yield return mounted;

        foreach (var held in _hands.EnumerateHeld(wearer))
            if (HasComp<PortableRadioComponent>(held))
                yield return held;

        foreach (var slot in new[] { "ears", "ears2" })
        {
            if (_inventory.TryGetSlotEntity(wearer, slot, out var item) && HasComp<HeadsetComponent>(item))
                yield return item.Value;
        }
    }

    public EntityUid? GetWearer(EntityUid radio)
    {
        if (!_containers.TryGetContainingContainer((radio, null, null), out var container))
            return null;

        var parent = container.Owner;
        if (HasComp<PortableRadioComponent>(radio) && container.ID != Mount)
            return _hands.IsHolding(parent, radio) ? parent : null;
        if (container.ID != Mount)
            return _inventory.TryGetContainingSlot((radio, null, null), out _) ? parent : null;

        if (!_containers.TryGetContainingContainer((parent, null, null), out var armorSlot) || armorSlot.ID != ArmorSlot
            || !_inventory.TryGetContainingSlot((parent, null, null), out _))
        {
            return null;
        }

        return armorSlot.Owner;
    }

    public bool TryJoeChannel(EntityUid user, string requested, out RadioChannelPrototype channel)
    {
        channel = null!;
        if (!HasComp<Content.Shared.CMU14.Threats.Mobs.WorkingJoe.WorkingJoeVoiceComponent>(user)
            || !TryComp(user, out IntrinsicRadioTransmitterComponent? transmitter))
            return false;

        var id = requested.Length == 0 ? "radioAI" : requested;
        return transmitter.Channels.Contains(id) && _prototypes.TryIndex<RadioChannelPrototype>(id, out channel!);
    }

    public bool TryGetActiveRadio(EntityUid wearer, out EntityUid radio)
    {
        radio = default;
        if (!TryComp(wearer, out WearingHeadsetComponent? wearing)
            || !HasComp<PortableRadioComponent>(wearing.Headset)
            || !TryComp(wearing.Headset, out HeadsetComponent? headset)
            || !headset.IsEquipped || !headset.Enabled || GetWearer(wearing.Headset) != wearer)
        {
            return false;
        }

        radio = wearing.Headset;
        return true;
    }

    public string GetChannel(EntityUid radio, EncryptionKeyHolderComponent keys)
    {
        var selected = CompOrNull<PortableRadioComponent>(radio)?.Channel;
        if (!string.IsNullOrEmpty(selected) && keys.Channels.Contains(selected))
            return selected;
        if (keys.DefaultChannel is { } fallback && keys.Channels.Contains(fallback))
            return fallback;

        var common = SharedChatSystem.CommonChannel.Id;
        if (CanTransmit(keys, common))
            return common;

        string? first = null;
        foreach (var channel in keys.Channels)
        {
            if (!keys.ReadOnlyChannels.Contains(channel) && (first == null || string.CompareOrdinal(channel.Id, first) < 0))
                first = channel.Id;
        }
        return first ?? keys.Channels.OrderBy(channel => channel.Id, StringComparer.Ordinal).FirstOrDefault().Id ?? "";
    }

    public bool SelectChannel(EntityUid radio, string channel)
    {
        if (!TryComp(radio, out PortableRadioComponent? portable)
            || !TryComp(radio, out EncryptionKeyHolderComponent? keys)
            || (channel.Length != 0 && (!keys.Channels.Contains(channel) || !_prototypes.HasIndex<RadioChannelPrototype>(channel))))
        {
            return false;
        }

        if (portable.Channel != channel)
        {
            portable.Channel = channel;
            Dirty(radio, portable);
        }
        return true;
    }

    private static bool CanTransmit(EncryptionKeyHolderComponent keys, string channel) =>
        keys.Channels.Contains(channel) && !keys.ReadOnlyChannels.Contains(channel);

    private void OnUseOnArmor(Entity<ArmorComponent> armor, ref InteractUsingEvent args) =>
        TryMount(armor, args);

    private void OnUseOnCMArmor(Entity<CMArmorComponent> armor, ref InteractUsingEvent args) =>
        TryMount(armor, args);

    public bool MountOnWearer(EntityUid wearer, EntityUid radio)
    {
        if (!_inventory.TryGetSlotEntity(wearer, ArmorSlot, out var armor)
            || !(HasComp<ArmorComponent>(armor) || HasComp<CMArmorComponent>(armor))
            || !HasComp<PortableRadioComponent>(radio))
            return false;
        EnsureComp<PortableRadioMountComponent>(armor.Value);
        var clip = _containers.EnsureContainer<ContainerSlot>(armor.Value, Mount);
        return clip.Count == 0 && _containers.Insert(radio, clip);
    }

    private void TryMount(EntityUid armor, InteractUsingEvent args)
    {
        if (args.Handled || !HasComp<PortableRadioComponent>(args.Used)
            || !TryComp(armor, out ClothingComponent? clothing) || (clothing.Slots & SlotFlags.OUTERCLOTHING) == 0)
        {
            return;
        }

        args.Handled = true;
        EnsureComp<PortableRadioMountComponent>(armor);
        var clip = _containers.EnsureContainer<ContainerSlot>(armor, Mount);
        if (clip.Count == 0)
            _containers.Insert(args.Used, clip);
        else
            _popup.PopupEntity(Loc.GetString("rucm-radio-mount-occupied"), armor, args.User);
    }

    private void OnArmorVerbs(Entity<PortableRadioMountComponent> armor, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null
            || GetMountedRadio(armor) is not { } radio)
        {
            return;
        }

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("rucm-radio-detach"),
            Act = () =>
            {
                if (_containers.TryGetContainer(armor, Mount, out var clip) && _containers.Remove(radio, clip))
                    _hands.PickupOrDrop(user, radio);
            },
        });
        AddChannelVerbs(radio, ref args);
    }

    private void OnRadioVerbs(Entity<PortableRadioComponent> radio, ref GetVerbsEvent<AlternativeVerb> args) =>
        AddChannelVerbs(radio, ref args);

    private void AddChannelVerbs(EntityUid radio, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !TryComp(radio, out EncryptionKeyHolderComponent? keys))
            return;

        var channels = keys.Channels.OrderBy(id => id.Id, StringComparer.Ordinal).ToArray();
        if (channels.Length < 2)
            return;

        var current = Array.FindIndex(channels, id => id.Id == GetChannel(radio, keys));
        foreach (var direction in new[] { -1, 1 })
        {
            var index = (current + direction + channels.Length) % channels.Length;
            var next = channels[index];
            if (!_prototypes.TryIndex(next, out var prototype))
                continue;

            args.Verbs.Add(new AlternativeVerb
            {
                Text = Loc.GetString(direction == 1 ? "rucm-radio-next" : "rucm-radio-prev", ("channel", ChannelLabel(keys, prototype))),
                Act = () => SelectChannel(radio, next.Id),
            });
        }
    }

    public string ChannelLabel(EncryptionKeyHolderComponent keys, RadioChannelPrototype channel) =>
        keys.ReadOnlyChannels.Contains(channel.ID)
            ? Loc.GetString("rucm-radio-listen-only", ("channel", channel.LocalizedName))
            : channel.LocalizedName;
}
