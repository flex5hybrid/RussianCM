using Robust.Shared.Prototypes;

namespace Content.Shared.CMU14.Threats;

/// <summary>
///     A party a planet can roll into a Distress Signal round on a chance, though the mode otherwise only schedules its
///     round-start survivors. One of <see cref="Arrivals"/> is picked when it rolls in; zero is round start.
/// </summary>
[DataDefinition]
public sealed partial class RareThirdPartyArrival
{
    [DataField(required: true)]
    public ProtoId<ThirdPartyPrototype> Party;

    [DataField]
    public float Chance = 0.1f;

    [DataField]
    public List<TimeSpan> Arrivals = new() { TimeSpan.Zero };
}
