using Content.Shared._RMC14.UniformAccessories;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.ActionBlocker;
using Content.Shared.CMU14.Radio;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.GameTicking;
using Content.Shared.Interaction.Events;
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
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private SharedUniformAccessorySystem _accessories = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<CMUVoiceRadioComponent, UseInHandEvent>(OnUse, before: [typeof(ClothingSystem)]);
        SubscribeLocalEvent<CMUVoiceRadioComponent, BoundUserInterfaceCheckRangeEvent>(OnUiRangeCheck);
        SubscribeLocalEvent<BoundUserInterfaceMessageAttempt>(OnUiMessageAttempt);
        Subs.BuiEvents<CMUVoiceRadioComponent>(CMUVoiceRadioUiKey.Key, subs =>
        {
            subs.Event<CMUVoiceRadioBuiMessage>(OnControl);
        });
        SubscribeLocalEvent<GetVerbsEvent<AlternativeVerb>>(AddControls);
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(MountIssuedRadio);
        SubscribeLocalEvent<CMUVoiceRadioComponent, EntGotInsertedIntoContainerMessage>(OnClipped);
        SubscribeLocalEvent<CMUVoiceRadioComponent, EntGotRemovedFromContainerMessage>(OnUnclipped);
        SubscribeLocalEvent<DidEquipEvent>(OnGarmentEquipped);
        SubscribeLocalEvent<DidUnequipEvent>(OnGarmentUnequipped);
    }

    private bool CanOperate(EntityUid user, EntityUid radio) =>
        _config.GetCVar(VoiceChatConfig.Enabled) && _blocker.CanInteract(user, null) && _radios.CanControl(user, radio);

    private void OnUse(Entity<CMUVoiceRadioComponent> radio, ref UseInHandEvent args)
    {
        if (!args.Handled && CanOperate(args.User, radio))
            args.Handled = _ui.TryToggleUi(radio.Owner, CMUVoiceRadioUiKey.Key, args.User);
    }

    private void OnUiRangeCheck(Entity<CMUVoiceRadioComponent> radio, ref BoundUserInterfaceCheckRangeEvent args)
    {
        if (args.UiKey is CMUVoiceRadioUiKey.Key)
            args.Result = CanOperate(args.Actor, radio) ? BoundUserInterfaceRangeResult.Pass : BoundUserInterfaceRangeResult.Fail;
    }

    private void OnUiMessageAttempt(ref BoundUserInterfaceMessageAttempt args)
    {
        // Reject inaccessible radios before the generic interface interaction check assumes they are in range.
        if (args.UiKey is CMUVoiceRadioUiKey.Key && !CanOperate(args.Actor, args.Target))
            args.Cancel();
    }

    private void OnControl(Entity<CMUVoiceRadioComponent> radio, ref CMUVoiceRadioBuiMessage args)
    {
        if (!CanOperate(args.Actor, radio))
            return;

        if (args.Channel == null)
            _radios.TogglePower(radio);
        else if (args.Channel.Length <= 96 && _radios.IsPowered(radio))
            _radios.SelectChannel(radio, args.Channel);
    }

    private void AddControls(GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var device = args.Target;
        if (!HasComp<CMUVoiceRadioComponent>(device) && _radios.TryGetMountedRadio(device, out var mounted))
            device = mounted;
        if (!_ui.HasUi(device, CMUVoiceRadioUiKey.Key) || !CanOperate(args.User, device))
            return;

        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("rucm-voice-radio-controls"),
            Act = () =>
            {
                if (CanOperate(args.User, device))
                    _ui.TryOpenUi(device, CMUVoiceRadioUiKey.Key, args.User);
            },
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
                || !_accessories.AllowsCategory(holder, "Utility"))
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
