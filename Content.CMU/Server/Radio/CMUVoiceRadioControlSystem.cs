using Content.Shared._RMC14.UniformAccessories;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.ActionBlocker;
using Content.Shared.CMU14.Radio;
using Content.Shared.GameTicking;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Radio.Components;
using Content.Shared.Verbs;
using Robust.Shared.Configuration;
using Robust.Shared.Containers;

namespace Content.Server.CMU14.Radio;

public sealed class CMUVoiceRadioControlSystem : EntitySystem
{
    [Dependency] private CMUVoiceRadioSystem _radios = default!;
    [Dependency] private IConfigurationManager _config = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedUniformAccessorySystem _accessories = default!;

    public override void Initialize()
    {
        SubscribeNetworkEvent<CMUVoiceRadioControlEvent>(OnControl);
        SubscribeLocalEvent<GetVerbsEvent<AlternativeVerb>>(AddControls);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(MountIssuedRadio);
        SubscribeLocalEvent<CMUVoiceRadioComponent, EntGotInsertedIntoContainerMessage>(OnClipped);
        SubscribeLocalEvent<CMUVoiceRadioComponent, EntGotRemovedFromContainerMessage>(OnUnclipped);
        SubscribeLocalEvent<DidEquipEvent>(OnGarmentEquipped);
        SubscribeLocalEvent<DidUnequipEvent>(OnGarmentUnequipped);
    }

    private void OnControl(CMUVoiceRadioControlEvent message, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is { } user && TryGetEntity(message.Radio, out var radio))
            ApplyControl(user, radio.Value, message.Channel);
    }

    private void ApplyControl(EntityUid user, EntityUid device, string? channel)
    {
        if (!_config.GetCVar(VoiceChatConfig.Enabled) || !_blocker.CanInteract(user, null)
            || !_radios.TryGetRadio(user, out var radio) || radio.Owner != device)
        {
            return;
        }

        if (channel == null)
            _radios.TogglePower(radio);
        else if (channel.Length <= 96)
            _radios.SelectChannel(radio, channel);
    }

    private void AddControls(GetVerbsEvent<AlternativeVerb> args)
    {
        if (!_config.GetCVar(VoiceChatConfig.Enabled) || !args.CanAccess || !args.CanInteract
            || !_radios.TryGetRadio(args.User, out var radio)
            || args.Target != radio.Owner && args.Target != Transform(radio.Owner).ParentUid)
        {
            return;
        }

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString(_radios.IsPowered(radio) ? "rucm-voice-radio-power-off" : "rucm-voice-radio-power-on"),
            Act = () => ApplyControl(args.User, radio.Owner, null),
        });

        var presets = _radios.GetChannels(radio);
        if (presets.Count < 2)
            return;

        var current = _radios.TryGetChannel(radio, out var channel) ? presets.IndexOf(channel) : 0;
        var next = presets[(current + 1) % presets.Count];
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("rucm-voice-radio-next-verb", ("channel", next.LocalizedName)),
            Act = () => ApplyControl(args.User, radio.Owner, next.ID),
        });
    }

    private void OnClipped(Entity<CMUVoiceRadioComponent> radio, ref EntGotInsertedIntoContainerMessage args) =>
        NotifyClip(radio, args.Container, true);

    private void OnUnclipped(Entity<CMUVoiceRadioComponent> radio, ref EntGotRemovedFromContainerMessage args) =>
        NotifyClip(radio, args.Container, false);

    private void NotifyClip(EntityUid radio, BaseContainer clip, bool mounted)
    {
        if (TryComp(clip.Owner, out UniformAccessoryHolderComponent? holder) && clip.ID == holder.ContainerId
            && _radios.TryGetArmorWearer(clip.Owner, out var wearer) && !TerminatingOrDeleted(wearer))
        {
            var change = new CMUVoiceRadioMountEvent(wearer, mounted);
            RaiseLocalEvent(radio, ref change);
        }
    }

    private void OnGarmentEquipped(DidEquipEvent args) => NotifyGarment(args.Equipment, args.EquipTarget, args.SlotFlags, true);

    private void OnGarmentUnequipped(DidUnequipEvent args) => NotifyGarment(args.Equipment, args.EquipTarget, args.SlotFlags, false);

    private void NotifyGarment(EntityUid armor, EntityUid wearer, SlotFlags slot, bool mounted)
    {
        if ((slot & (SlotFlags.OUTERCLOTHING | SlotFlags.INNERCLOTHING)) == 0
            || TerminatingOrDeleted(wearer)
            || !TryComp(armor, out UniformAccessoryHolderComponent? holder)
            || !_container.TryGetContainer(armor, holder.ContainerId, out var accessories))
        {
            return;
        }

        foreach (var item in accessories.ContainedEntities)
        {
            if (!HasComp<CMUVoiceRadioComponent>(item))
                continue;
            var change = new CMUVoiceRadioMountEvent(wearer, mounted);
            RaiseLocalEvent(item, ref change);
        }
    }

    private void MountIssuedRadio(PlayerSpawnCompleteEvent args)
    {
        if (!_config.GetCVar(VoiceChatConfig.Enabled)
            || !TryComp(args.Mob, out WearingHeadsetComponent? wearing)
            || !HasComp<CMUVoiceRadioComponent>(wearing.Headset)
            || !HasComp<UniformAccessoryComponent>(wearing.Headset))
        {
            return;
        }

        // Keep issued loadouts and their keys intact. Only relocate the same item if armor has a free clip.
        var slots = _inventory.GetSlotEnumerator(args.Mob, SlotFlags.OUTERCLOTHING);
        while (slots.MoveNext(out var slot))
        {
            if (slot.ContainedEntity is not { } armor || !TryComp(armor, out UniformAccessoryHolderComponent? holder)
                || !holder.AllowedCategories.Contains("Utility"))
            {
                continue;
            }

            if (_container.TryGetContainer(armor, holder.ContainerId, out var container))
            {
                var occupied = false;
                foreach (var item in container.ContainedEntities)
                    occupied |= TryComp(item, out UniformAccessoryComponent? accessory) && accessory.Category == "Utility";
                if (occupied)
                    continue;
            }

            if (_accessories.TryInsertUniformAccessory(wearing.Headset, armor, args.Mob))
                return;
        }
    }
}
