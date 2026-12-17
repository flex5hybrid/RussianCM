using Content.Shared.CMU14.Threats.Mobs.CLF;
using Content.Shared.Mind;
using Content.Shared.Popups;
using Content.Shared.Roles.Jobs;

namespace Content.Shared._RMC14.Intel.Tech;

public sealed partial class TechSystem
{
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedPopupSystem _popup = default!;

    private bool CanCallCellSupport(EntityUid user)
    {
        if (HasComp<CLFMemberComponent>(user) &&
            _minds.TryGetMind(user, out var mind, out _) &&
            _jobs.MindTryGetJobId(mind, out var job) &&
            job?.Id is "AU14JobCLFCellLeader" or "AU14JobCLFRadioOperator" or "AU14JobCLFPhysician")
            return true;

        _popup.PopupEntity(Loc.GetString("cmu-tech-cell-call-in-restricted"), user, user);
        return false;
    }
}
