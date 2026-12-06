using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Round.Antags.Arsonist;

/// <summary>
/// The arsonist's crafting bonus stays with the finished Molotov when it changes hands.
/// </summary>
[RegisterComponent]
public sealed partial class CMUArsonistMolotovComponent : Component
{
    [DataField]
    public int SpreadDepth = 3;

    /// <summary>Ground fire for ordinary fuel. Special fuels keep their own fire prototype.</summary>
    [DataField]
    public EntProtoId Fire = "AU14TileFire";
}
