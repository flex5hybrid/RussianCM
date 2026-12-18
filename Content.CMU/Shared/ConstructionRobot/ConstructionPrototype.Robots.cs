namespace Content.Shared.Construction.Prototypes;

public sealed partial class ConstructionPrototype
{
    /// <summary>The operator can place the plan. A construction UGV must carry it out.</summary>
    [DataField]
    public bool RobotOnly;

    /// <summary>Optional final node in the output entity's graph, after the UGV builds the frame.</summary>
    [DataField]
    public string? RobotFinishNode;
}
