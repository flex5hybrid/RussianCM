using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats;

/// <summary>A nightmare role that can fill a slot in the announced survivor roster.</summary>
[RegisterComponent]
public sealed partial class CMUSurvivorScaledSpawnerComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Prototype;

    /// <summary>Matches the survivor party that may use this marker.</summary>
    [DataField(required: true)]
    public string Group = string.Empty;

    /// <summary>Lower spawns first; equal priorities are picked at random.</summary>
    [DataField]
    public int Priority;

    /// <summary>
    /// Objectives given to the party's survivors when this spawner is used, so they learn who they share the planet
    /// with (the Lasalle survivors are told the HIG are there to purge them).
    /// </summary>
    [DataField]
    public List<EntProtoId> SurvivorObjectives = new();
}
