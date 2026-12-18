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

    /// <summary>The spawner is only used when its group gets at least this many bodies (the synthetic skips the small team).</summary>
    [DataField]
    public int MinimumCount;

    /// <summary>The body starts inside the hypersleep chamber on its tile (or the nearest free one), waking on the first step.</summary>
    [DataField]
    public bool HyperSleep;

    /// <summary>
    /// With <see cref="HyperSleep"/>: a body nobody has taken is deleted while still in its pod once this long has
    /// passed since it spawned, or as soon as a dropship that was docked on its ship at spawn takes off.
    /// </summary>
    [DataField]
    public TimeSpan? UnclaimedDespawnDelay;

    /// <summary>
    /// Objectives given to the party's survivors when this spawner is used, so they learn who they share the planet
    /// with (the Lasalle survivors are told the HIG are there to purge them).
    /// </summary>
    [DataField]
    public List<EntProtoId> SurvivorObjectives = new();
}
