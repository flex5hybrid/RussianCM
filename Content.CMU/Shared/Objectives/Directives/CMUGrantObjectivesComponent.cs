using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Objectives.Directives;

/// <summary>
///     Gives the mind that takes this body these objectives, once.
/// </summary>
[RegisterComponent]
public sealed partial class CMUGrantObjectivesComponent : Component
{
    [DataField(required: true)]
    public List<EntProtoId> Objectives = new();

    public bool Granted;
}
