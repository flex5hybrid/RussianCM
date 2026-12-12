using Content.Shared._RMC14.UniformAccessories;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Radio;

public sealed class CMUVoiceRadioSystem : EntitySystem
{
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUVoiceRadioComponent, AccessibleOverrideEvent>(OnMountedAccess);
    }

    private void OnMountedAccess(Entity<CMUVoiceRadioComponent> radio, ref AccessibleOverrideEvent args)
    {
        if (args.Target != radio.Owner || args.Handled && !args.Accessible)
            return;

        // The clip is nested in worn armor, so ordinary direct-container checks cannot reach it.
        if (TryGetMountedWearer(radio, out var wearer) && wearer == args.User)
        {
            args.Handled = true;
            args.Accessible = true;
        }
    }

    public bool TryGetRadio(EntityUid user, out Entity<CMUVoiceRadioComponent> radio)
    {
        // An active handheld takes priority over the set clipped to the body.
        if (_hands.TryGetActiveItem(user, out var hand) && TryComp(hand, out CMUVoiceRadioComponent? handheld))
        {
            radio = (hand.Value, handheld);
            return true;
        }

        return TryGetWornRadio(user, out radio);
    }

    public bool TryGetWornRadio(EntityUid user, out Entity<CMUVoiceRadioComponent> radio)
    {
        if (TryGetAttached(user, SlotFlags.OUTERCLOTHING, out radio)
            || TryGetAttached(user, SlotFlags.INNERCLOTHING, out radio))
        {
            return true;
        }

        // Legacy loadouts may still issue a portable set through the ears slot.
        if (TryComp(user, out WearingHeadsetComponent? worn)
            && worn.Headset.IsValid()
            && TryComp(worn.Headset, out CMUVoiceRadioComponent? issued)
            && TryComp(worn.Headset, out TransformComponent? transform)
            && transform.ParentUid == user)
        {
            radio = (worn.Headset, issued);
            return true;
        }

        radio = default;
        return false;
    }

    public bool TryGetArmorWearer(EntityUid armor, out EntityUid wearer)
    {
        wearer = default;
        if (!TryComp(armor, out TransformComponent? transform)
            || !_inventory.TryGetContainingSlot(armor, out var slot)
            || (slot.SlotFlags & (SlotFlags.OUTERCLOTHING | SlotFlags.INNERCLOTHING)) == 0)
        {
            return false;
        }

        wearer = transform.ParentUid;
        return wearer.IsValid();
    }

    public bool TryGetMountedWearer(EntityUid radio, out EntityUid wearer)
    {
        wearer = default;
        return _containers.TryGetContainingContainer(radio, out var clip)
            && TryComp(clip.Owner, out UniformAccessoryHolderComponent? holder)
            && clip.ID == holder.ContainerId
            && TryGetArmorWearer(clip.Owner, out wearer);
    }

    public bool HasMountedFeature<T>(EntityUid wearer) where T : IComponent =>
        TryGetAttached(wearer, SlotFlags.OUTERCLOTHING, out var outer) && HasComp<T>(outer)
        || TryGetAttached(wearer, SlotFlags.INNERCLOTHING, out var inner) && HasComp<T>(inner);

    /// <summary>Whether a player can operate this particular radio independently of their current VOIP route.</summary>
    public bool CanControl(EntityUid user, EntityUid radio) =>
        radio.IsValid() && TryComp(radio, out TransformComponent? transform)
        && (_hands.TryGetActiveItem(user, out var held) && held == radio
            || TryGetMountedWearer(radio, out var wearer) && wearer == user
            || TryComp(user, out WearingHeadsetComponent? worn) && worn.Headset == radio && transform.ParentUid == user);

    public bool TryGetMountedRadio(EntityUid armor, out Entity<CMUVoiceRadioComponent> radio)
    {
        if (TryComp(armor, out UniformAccessoryHolderComponent? holder)
            && _containers.TryGetContainer(armor, holder.ContainerId, out var accessories))
        {
            foreach (var item in accessories.ContainedEntities)
            {
                if (TryComp(item, out CMUVoiceRadioComponent? portable))
                {
                    radio = (item, portable);
                    return true;
                }
            }
        }

        radio = default;
        return false;
    }

    private bool TryGetAttached(EntityUid user, SlotFlags flags, out Entity<CMUVoiceRadioComponent> radio)
    {
        var slots = _inventory.GetSlotEnumerator(user, flags);
        while (slots.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is { } clothing && TryGetMountedRadio(clothing, out radio))
                return true;
        }

        radio = default;
        return false;
    }

    private HashSet<ProtoId<RadioChannelPrototype>> Channels(Entity<CMUVoiceRadioComponent> radio,
        out ProtoId<RadioChannelPrototype>? defaultChannel)
    {
        if (TryComp(radio, out EncryptionKeyHolderComponent? keys))
        {
            defaultChannel = keys.DefaultChannel == null ? (ProtoId<RadioChannelPrototype>?) null : new ProtoId<RadioChannelPrototype>(keys.DefaultChannel);
            return keys.Channels;
        }

        if (TryComp(radio, out AccessoryHeadsetComponent? accessory))
        {
            defaultChannel = accessory.DefaultChannel;
            return accessory.Channels;
        }

        defaultChannel = null;
        return radio.Comp.FixedChannels;
    }

    public bool IsPowered(Entity<CMUVoiceRadioComponent> radio) =>
        radio.Comp.Powered && (!TryComp(radio, out HeadsetComponent? headset) || headset.Enabled);

    public bool CanTransmit(Entity<CMUVoiceRadioComponent> radio, string channel) =>
        !TryComp(radio, out EncryptionKeyHolderComponent? keys) || !keys.ReadOnlyChannels.Contains(channel);

    public bool TryGetChannel(Entity<CMUVoiceRadioComponent> radio, out RadioChannelPrototype channel)
    {
        var choices = Channels(radio, out var defaultChannel);
        if (radio.Comp.SelectedChannel is { } selected && choices.Contains(selected)
            && _prototypes.TryIndex(selected, out var tuned))
        {
            channel = tuned;
            return true;
        }
        if (defaultChannel is { } preferred && choices.Contains(preferred)
            && _prototypes.TryIndex(preferred, out tuned))
        {
            channel = tuned;
            return true;
        }

        channel = null!;
        foreach (var id in choices)
        {
            if (_prototypes.TryIndex(id, out var candidate) && (channel == null || Compare(candidate, channel) < 0))
                channel = candidate;
        }
        return channel != null;
    }

    public List<RadioChannelPrototype> GetChannels(Entity<CMUVoiceRadioComponent> radio)
    {
        var result = new List<RadioChannelPrototype>();
        foreach (var id in Channels(radio, out _))
        {
            if (_prototypes.TryIndex(id, out var channel))
                result.Add(channel);
        }
        result.Sort(Compare);
        return result;
    }

    private static int Compare(RadioChannelPrototype a, RadioChannelPrototype b)
    {
        var frequency = a.Frequency.CompareTo(b.Frequency);
        return frequency != 0 ? frequency : string.CompareOrdinal(a.ID, b.ID);
    }

    public bool SelectChannel(Entity<CMUVoiceRadioComponent> radio, string channel)
    {
        if (!Channels(radio, out _).Contains(channel) || !_prototypes.HasIndex<RadioChannelPrototype>(channel))
            return false;

        radio.Comp.SelectedChannel = new ProtoId<RadioChannelPrototype>(channel);
        Dirty(radio);
        return true;
    }

    public void TogglePower(Entity<CMUVoiceRadioComponent> radio)
    {
        radio.Comp.Powered = !radio.Comp.Powered;
        Dirty(radio);
    }
}

/// <summary>A clipped portable radio provides its issued equipment features while the garment is worn.</summary>
[ByRefEvent]
public readonly record struct CMUVoiceRadioMountEvent(EntityUid Wearer, bool Mounted);
