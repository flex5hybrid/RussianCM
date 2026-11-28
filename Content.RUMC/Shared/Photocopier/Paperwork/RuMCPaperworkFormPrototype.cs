using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Shared._RuMC.Photocopier.Paperwork;

[Prototype("RuMCPaperworkForm")]
public sealed partial class RuMCPaperworkFormPrototype : IPrototype
{
    [ViewVariables]
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField(required: true)]
    public RuMCPaperworkFormCategory Category { get; private set; } = default!;

    [DataField(required: true)]
    public string Name = default!;

    [DataField(required: true)]
    public ResPath Text = default!;

    [DataField(required: true)]
    public EntProtoId PaperPrototype = default!;
}
