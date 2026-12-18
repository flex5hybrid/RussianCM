using System.Linq;
using Content.Shared._RMC14.Stun;
using Content.Shared.CMU14.Marines;
using Content.Shared.Bed.Sleep;
using Content.Shared.Ghost.Components;
using Content.Shared.Inventory;
using Content.Shared.Mobs.Systems;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.Prototypes;

// ReSharper disable CheckNamespace
namespace Content.Server._RMC14.Marines;

// CMU14: RMC-14#11337, hearing announcements is decided by the headset. A mob hears a faction's announcements only while
// alive, awake and tuned to one of that faction's nets: a worn headset (or helmet headset, or intrinsic radio) carrying
// a channel whose faction is the announcing one. Every GOVFOR, OPFOR, CLF and Lasalle channel declares its faction, so
// the headsets need no extra tagging. A faction with no net of its own (WEYU) has nothing to tune to, so its people hear
// as before. Aboard a warship the ship's PA carries it without one. Ghosts hear everything.
public sealed partial class MarineAnnounceSystem
{
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    public bool CanHearAnnouncement(EntityUid uid, string faction)
    {
        if (HasComp<GhostComponent>(uid))
            return true;

        if (!_mobState.IsAlive(uid) ||
            HasComp<RMCUnconsciousComponent>(uid) ||
            HasComp<SleepingComponent>(uid))
        {
            return false;
        }

        var xform = Transform(uid);
        if (HasComp<WarshipComponent>(xform.MapUid) || HasComp<WarshipComponent>(xform.GridUid))
            return true;

        return IsTunedTo(uid, faction);
    }

    private bool IsTunedTo(EntityUid uid, string faction)
    {
        if (!HasOwnNet(faction))
            return true;

        if (TryComp(uid, out ActiveRadioComponent? intrinsic) && CarriesNet(intrinsic, faction))
            return true;

        if (!_inventory.TryGetContainerSlotEnumerator(uid, out var slots, SlotFlags.EARS))
            return false;

        while (slots.NextItem(out var item))
        {
            if (TryComp(item, out ActiveRadioComponent? headset) && CarriesNet(headset, faction))
                return true;
        }

        return false;
    }

    private bool HasOwnNet(string faction)
    {
        return NetChannels(faction).Any();
    }

    /// <summary>The radio channels that make up a faction's net.</summary>
    public IEnumerable<ProtoId<RadioChannelPrototype>> NetChannels(string faction)
    {
        foreach (var channel in ProtoMan.EnumeratePrototypes<RadioChannelPrototype>())
        {
            if (string.Equals(channel.Faction, faction, StringComparison.OrdinalIgnoreCase))
                yield return channel.ID;
        }
    }

    private bool CarriesNet(ActiveRadioComponent radio, string faction)
    {
        foreach (var channel in radio.Channels)
        {
            if (ProtoMan.TryIndex<RadioChannelPrototype>(channel, out var proto) &&
                string.Equals(proto.Faction, faction, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
