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
}
