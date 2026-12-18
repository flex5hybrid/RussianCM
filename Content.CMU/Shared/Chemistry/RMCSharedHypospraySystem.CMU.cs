using Content.Shared.CMU14.Threats.Mobs.CLF;
using Content.Shared.NPC.Components;

namespace Content.Shared._RMC14.Chemistry;

public abstract partial class RMCSharedHypospraySystem
{
    private bool SharesMedicalFaction(EntityUid user, EntityUid target)
    {
        // Cell members also have the civilian faction for their cover.
        if (HasComp<CLFMemberComponent>(user) || HasComp<CLFMemberComponent>(target))
            return HasComp<CLFMemberComponent>(user) && HasComp<CLFMemberComponent>(target);

        return TryComp(user, out NpcFactionMemberComponent? source) &&
               TryComp(target, out NpcFactionMemberComponent? recipient) &&
               source.Factions.Overlaps(recipient.Factions);
    }
}
