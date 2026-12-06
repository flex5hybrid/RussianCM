using Content.Server.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.CMU14.Threats;

namespace Content.Server.Ghost.Roles;

// CMU14: survivor-scaled slots (the nightmare HIG) stay off the ghost role list until CMUSurvivorJoeSystem has trimmed
// them to the survivor bracket, so a ghost can't claim a body the trim is about to remove.
public sealed partial class GhostRoleSystem
{
    [Dependency] private CMUSurvivorJoeSystem _cmuSurvivorJoe = default!;

    private bool CMUIsHeldSurvivorScaledSlot(EntityUid uid)
    {
        return !_cmuSurvivorJoe.ScaledSlotsTrimmed &&
               TryComp(uid, out CMUSurvivorScaledSlotComponent? slot) &&
               slot.Held;
    }
}
