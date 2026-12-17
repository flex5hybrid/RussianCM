using Content.Shared.CMU14.Squads;

namespace Content.Shared._RMC14.Marines.Squads;

// CMU14: a squad's own leader icon, and the jobs that keep their icon when promoted (SquadTeamComponent.CMULeader).
public sealed partial class SquadSystem
{
    private void CMUApplyLeaderIcon(EntityUid leader, SquadLeaderComponent leaderComp)
    {
        if (!_squadMemberQuery.TryComp(leader, out var member) ||
            !_squadTeamQuery.TryComp(member.Squad, out var team))
        {
            return;
        }

        if (team.CMULeaderIconOverride is { } icon)
            leaderComp.Icon = icon;

        if (team.CMULeaderKeepIconJobs.Count > 0 && CMUHasAnyJob(leader, team.CMULeaderKeepIconJobs))
            EnsureComp<CMUKeepJobIconComponent>(leader);
    }

    private bool CMUHasAnyJob(EntityUid uid, List<string> jobs)
    {
        if (_originalRoleQuery.CompOrNull(uid)?.Job is { } original && jobs.Contains(original.Id))
            return true;

        if (_mind.TryGetMind(uid, out var mindId, out _) &&
            _job.MindTryGetJobId(mindId, out var job) &&
            job is { } mindJob &&
            jobs.Contains(mindJob.Id))
        {
            return true;
        }

        return MetaData(uid).EntityPrototype?.ID is { } proto && jobs.Contains(proto);
    }
}
