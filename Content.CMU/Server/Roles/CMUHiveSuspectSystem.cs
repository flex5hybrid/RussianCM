using Content.Server.CMU14.Round;
using Content.Shared.CMU14.Roles;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.Roles.Jobs;
using Content.Shared.Verbs;

namespace Content.Server.CMU14.Roles;

public sealed partial class CMUHiveSuspectSystem : EntitySystem
{
    [Dependency] private AuRoundSystem _round = default!;
    [Dependency] private SharedMindSystem _minds = default!;
    [Dependency] private SharedJobSystem _jobs = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobs = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<HumanoidProfileComponent, GetVerbsEvent<UtilityVerb>>(OnVerbs);
    }

    private bool CanDesignate(EntityUid officer, EntityUid target)
    {
        return officer != target && _round.SelectedPreset?.ID == AuRoundSystem.DistressSignalPresetId &&
               _mobs.IsAlive(officer) && TryComp(officer, out NpcFactionMemberComponent? member) &&
               member.Factions.Contains("GOVFOR") && _minds.TryGetMind(officer, out var mind, out _) &&
               _jobs.MindTryGetJobId(mind, out var job) &&
               job?.Id is "AU14JobGOVFORPlatCo" or "AU14JobGOVFORAdjutant" &&
               _interaction.InRangeUnobstructed(officer, target);
    }

    private void OnVerbs(Entity<HumanoidProfileComponent> target, ref GetVerbsEvent<UtilityVerb> args)
    {
        var officer = args.User;
        if (!args.CanAccess || !args.CanInteract || !CanDesignate(officer, target))
            return;

        var marked = HasComp<CMUHiveSuspectComponent>(target);
        args.Verbs.Add(new UtilityVerb
        {
            Text = Loc.GetString(marked ? "cmu-hive-clear" : "cmu-hive-mark"),
            Act = () =>
            {
                if (!CanDesignate(officer, target))
                    return;

                if (marked)
                    RemComp<CMUHiveSuspectComponent>(target);
                else
                    EnsureComp<CMUHiveSuspectComponent>(target);
            },
        });
    }
}
