using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats;

/// <summary>
/// A mapped spawn point for a ghost-role body whose numbers follow the roundstart survivor bracket (the nightmare HIG).
/// When a survivor party spawns, its <c>scaledSpawns</c> say how many bodies each <see cref="Group"/> gets; that many
/// of the group's spawners spawn <see cref="Prototype"/>, lowest <see cref="Priority"/> first, and are used up.
/// Nothing spawns from a spawner whose bracket doesn't reach it.
/// </summary>
[RegisterComponent]
public sealed partial class CMUSurvivorScaledSpawnerComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Prototype;

    /// <summary>Spawners in the same group share one count, set per survivor party.</summary>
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
