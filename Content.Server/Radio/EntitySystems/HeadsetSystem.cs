using Content.Shared._RMC14.Chat;
using Content.Shared.Chat;
using Content.Shared.Inventory.Events;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server.Radio.EntitySystems;

public sealed partial class HeadsetSystem : SharedHeadsetSystem
{
    [Dependency] private INetManager _netMan = default!;
    [Dependency] private RadioSystem _radio = default!;

    //RMC14
    [Dependency] private SharedCMChatSystem _cmChat = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HeadsetComponent, RadioReceiveEvent>(OnHeadsetReceive);
        SubscribeLocalEvent<HeadsetComponent, EncryptionChannelsChangedEvent>(OnKeysChanged);

        SubscribeLocalEvent<WearingHeadsetComponent, EntitySpokeEvent>(OnSpeak);
        InitializePortableRadios(); // CMU14
    }

    private void OnKeysChanged(EntityUid uid, HeadsetComponent component, EncryptionChannelsChangedEvent args)
    {
        UpdateRadioChannels(uid, component, args.Component);
    }

    private void UpdateRadioChannels(EntityUid uid, HeadsetComponent headset, EncryptionKeyHolderComponent? keyHolder = null)
    {
        // make sure to not add ActiveRadioComponent when headset is being deleted
        if (HasComp<Content.Shared._RuCM.VoiceChat.ActiveHeadphonesComponent>(uid)
            || !headset.Enabled || MetaData(uid).EntityLifeStage >= EntityLifeStage.Terminating)
            return;

        if (!Resolve(uid, ref keyHolder))
            return;

        if (keyHolder.Channels.Count == 0)
            RemComp<ActiveRadioComponent>(uid);
        else
            EnsureComp<ActiveRadioComponent>(uid).Channels = [.. keyHolder.Channels];
    }

    private void OnSpeak(EntityUid uid, WearingHeadsetComponent component, EntitySpokeEvent args)
    {
        if (args.Channel != null && HasComp<Content.Shared._RuCM.VoiceChat.PortableRadioComponent>(component.Headset)
            && (!_portables.TryGetActiveRadio(uid, out var current) || current != component.Headset
                || !TryComp(current, out EncryptionKeyHolderComponent? holder)
                || _portables.GetChannel(current, holder) != args.Channel.ID))
            return;

        if (args.Channel != null
            && TryComp(component.Headset, out EncryptionKeyHolderComponent? keys)
            && keys.Channels.Contains(args.Channel.ID))
        {
            //RMC14
            if (keys.ReadOnlyChannels.Contains(args.Channel.ID))
            {
                _cmChat.ChatMessageToOne("You hear a crackle as if nothing goes through", args.Source);
                args.Channel = null;
                return;
            }
            _radio.SendRadioMessage(uid, args.Message, args.Channel, component.Headset, args.Language);
            args.Channel = null; // prevent duplicate messages from other listeners.
        }
    }

    protected override void OnGotEquipped(EntityUid uid, HeadsetComponent component, GotEquippedEvent args)
    {
        base.OnGotEquipped(uid, component, args);
        if (component.IsEquipped && component.Enabled)
        {
            RefreshWearingRadio(args.EquipTarget, uid); // CMU14
            UpdateRadioChannels(uid, component);
        }
    }

    protected override void OnGotUnequipped(EntityUid uid, HeadsetComponent component, GotUnequippedEvent args)
    {
        base.OnGotUnequipped(uid, component, args);
        RemComp<ActiveRadioComponent>(uid);
        RefreshWearingRadio(args.EquipTarget); // CMU14
    }

    public void SetEnabled(EntityUid uid, bool value, HeadsetComponent? component = null)
    {
        if (!Resolve(uid, ref component))
            return;

        if (component.Enabled == value)
            return;

        component.Enabled = value;
        Dirty(uid, component);

        if (!value)
        {
            RemCompDeferred<ActiveRadioComponent>(uid);

            // CMU14: the parent is the armor for a clipped radio.
            if (component.IsEquipped && _portables.GetWearer(uid) is { } disabledWearer)
                RefreshWearingRadio(disabledWearer);
        }
        else if (component.IsEquipped && _portables.GetWearer(uid) is { } wearer) // CMU14
        {
            RefreshWearingRadio(wearer, uid); // CMU14
            UpdateRadioChannels(uid, component);
        }
    }

    private void OnHeadsetReceive(EntityUid uid, HeadsetComponent component, ref RadioReceiveEvent args)
    {
        // TODO: change this when a code refactor is done
        // this is currently done this way because receiving radio messages on an entity otherwise requires that entity
        // to have an ActiveRadioComponent

        if (HasComp<Content.Shared._RuCM.VoiceChat.PortableRadioComponent>(uid)
            && (!component.IsEquipped || _portables.GetWearer(uid) == null))
            return;
        var parent = _portables.GetWearer(uid) ?? Transform(uid).ParentUid; // CMU14

        if (parent.IsValid())
        {
            var relayEvent = new HeadsetRadioReceiveRelayEvent(args);
            RaiseLocalEvent(parent, ref relayEvent);
        }

        if (TryComp(parent, out ActorComponent? actor))
            _netMan.ServerSendMessage(args.ChatMsg, actor.PlayerSession.Channel);
    }
}
