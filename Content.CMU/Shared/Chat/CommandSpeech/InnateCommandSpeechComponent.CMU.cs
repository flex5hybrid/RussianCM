using Robust.Shared.Prototypes;

namespace Content.Shared._RMC14.Chat;

// CMU14: RMC-14/RMC-14#10523, innate command speech is a toggle action instead of always on.
public sealed partial class InnateCommandSpeechComponent
{
    [DataField]
    public EntProtoId CommandSpeechActionId = "CMUActionCommandSpeechToggle";

    [DataField]
    public EntityUid? CommandSpeechAction;

    [DataField, AutoNetworkedField]
    public bool Active;
}
