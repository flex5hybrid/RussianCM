using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Xenomorphs.Construction;

/// <summary>
/// Links the two halves of a buildable resin z-level ladder.
/// The lower half spawns the matching down-ladder on the level above when it initializes.
/// </summary>
[RegisterComponent]
public sealed partial class XenoResinLadderComponent : Component
{
    /// <summary>
    /// Whether this half should create its counterpart on the level above.
    /// </summary>
    [DataField]
    public bool SpawnPair = true;

    /// <summary>
    /// Prototype spawned on the level above when <see cref="SpawnPair"/> is true.
    /// </summary>
    [DataField]
    public EntProtoId UpperPrototype = "CMUXenoResinLadderDown";

    /// <summary>
    /// The linked half, if both ends were created successfully.
    /// Not serialized: it is rebuilt whenever the lower ladder initializes.
    /// </summary>
    public EntityUid? Other;

    /// <summary>
    /// Scab resin spawned around the upper landing so the ladder has footing.
    /// Not serialized: terrain persists independently once created.
    /// </summary>
    public List<EntityUid> Footing = new();
}
