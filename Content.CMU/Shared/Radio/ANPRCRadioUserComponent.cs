using Content.Shared._RMC14.Marines.Skills;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Radio;

[RegisterComponent, NetworkedComponent]
public sealed partial class ANPRCRadioUserComponent : Component
{
    public static readonly EntProtoId<SkillDefinitionComponent> RadioSkill = "CMUSkillRadio";
}
