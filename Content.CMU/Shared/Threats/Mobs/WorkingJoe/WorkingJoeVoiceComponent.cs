using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats.Mobs.WorkingJoe;

[RegisterComponent, NetworkedComponent]
public sealed partial class WorkingJoeVoiceComponent : Component
{
    [DataField]
    public EntProtoId Action = "ActionWorkingJoeVoice";

    [DataField]
    public EntityUid? ActionEntity;

    [DataField]
    public string VoiceTag = "WorkingJoe";

    [DataField]
    public string SoundPrefix = "AU14";

    [DataField]
    public List<string> DeathSounds = new()
    {
        "AU14WorkingJoeDeathNormalVar1",
        "AU14WorkingJoeDeathNormalVar2",
        "AU14WorkingJoeDeathTomorrowVar1",
        "AU14WorkingJoeDeathTomorrowVar2",
        "AU14WorkingJoeSilenceVar1",
        "AU14WorkingJoeSilenceVar2",
        "AU14WorkingJoeSilenceVar3",
        "AU14WorkingJoeSilenceVar4",
        "AU14WorkingJoeToSleepPerchanceToDreamVar1"
    };
}
