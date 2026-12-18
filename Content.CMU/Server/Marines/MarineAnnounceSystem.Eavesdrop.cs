using Content.Shared._RMC14.Stun;
using Content.Shared._RMC14.Survivor;
using Content.Shared.Bed.Sleep;
using Content.Shared.Ghost.Components;
using Robust.Shared.Player;

// ReSharper disable CheckNamespace
namespace Content.Server._RMC14.Marines;

// CMU14: whoever wears a captured headset on a faction's net hears that faction's announcements, whatever side they are
// on: survivors, colonists, CLF, HIG, or the enemy faction itself.
public sealed partial class MarineAnnounceSystem
{
    /// <summary>Whether someone is listening in on <paramref name="net"/> through a captured headset.</summary>
    public bool IsEavesdropping(EntityUid uid, string net)
    {
        if (HasComp<GhostComponent>(uid) || IsCMUAnnouncementExcluded(uid))
            return false;

        // A faction with no net of its own has no headset to capture.
        if (!HasOwnNet(net))
            return false;

        if (!_mobState.IsAlive(uid) ||
            HasComp<RMCUnconsciousComponent>(uid) ||
            HasComp<SleepingComponent>(uid))
        {
            return false;
        }

        return IsTunedTo(uid, net);
    }

    /// <summary>Removes survivors from an announcement unless they are listening in through a captured headset.</summary>
    private void RemoveSurvivors(Filter filter, string? net)
    {
        filter.RemoveWhereAttachedEntity(e =>
            HasComp<RMCSurvivorComponent>(e) && (net == null || !IsEavesdropping(e, net)));
    }
}
