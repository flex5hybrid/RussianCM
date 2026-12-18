using Content.Shared.Radio;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._RMC14.Marines.Squads;

// CMU14: squads that are not marine squads (the Lasalle HIG) pick their own leader icon and leader radio.
public sealed partial class SquadTeamComponent
{
    /// <summary>
    ///     The HUD icon a promoted leader of this squad shows, in place of the one the overwatch console picks.
    /// </summary>
    [DataField("cmuLeaderIconOverride")]
    public SpriteSpecifier.Rsi? CMULeaderIconOverride;

    /// <summary>
    ///     Jobs (or the ghost role bodies of the same id) that keep their own HUD icon when promoted to lead this
    ///     squad, like a field commander.
    /// </summary>
    [DataField("cmuLeaderKeepIconJobs")]
    public List<string> CMULeaderKeepIconJobs = new();

    /// <summary>
    ///     The radio channels a promoted leader's headset gains. Null gives the squad group's command channels.
    /// </summary>
    [DataField("cmuLeaderChannels")]
    public HashSet<ProtoId<RadioChannelPrototype>>? CMULeaderChannels;
}
