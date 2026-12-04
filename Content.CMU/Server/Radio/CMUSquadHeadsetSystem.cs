using Content.Shared._RMC14.Marines.Squads;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;

namespace Content.Server.CMU14.Radio;

public sealed partial class CMUSquadHeadsetSystem : EntitySystem
{
    [Dependency] private EncryptionKeySystem _encryption = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<EncryptionKeyHolderComponent, GotEquippedEvent>(OnEquipped);
    }

    private void OnEquipped(Entity<EncryptionKeyHolderComponent> headset, ref GotEquippedEvent args)
    {
        if ((args.SlotFlags & SlotFlags.EARS) == 0 ||
            !TryComp<SquadMemberComponent>(args.EquipTarget, out var member) ||
            !TryComp<SquadTeamComponent>(member.Squad, out var squad) ||
            squad.Group != "GOVFOR" || squad.Radio is not { } channel)
            return;

        // Squad assignment normally programs the key in the worn headset. A fresh spare missed that event.
        foreach (var key in headset.Comp.KeyContainer.ContainedEntities)
        {
            if (Prototype(key)?.ID != "AU14EncryptionKeyGovfor" ||
                !TryComp<EncryptionKeyComponent>(key, out var encryptionKey) ||
                encryptionKey.Channels.Count != 0)
                continue;

            encryptionKey.Channels.Add(channel);
            encryptionKey.DefaultChannel = channel;
            Dirty(key, encryptionKey);
            _encryption.UpdateChannels(headset, headset.Comp);
            break;
        }
    }
}
