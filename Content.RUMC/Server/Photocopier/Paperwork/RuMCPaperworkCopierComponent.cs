using Content.Shared.RuMC.Photocopier.Paperwork;
using Content.Shared.Containers.ItemSlots;
using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Server.RuMC.Photocopier.Paperwork;

[RegisterComponent]
public sealed partial class RuMCPaperworkCopierComponent : Component
{
    /// <summary>
    /// Slot for the copied document
    /// </summary>
    [DataField(required: true)]
    public ItemSlot PaperSlot = new();

    [DataField]
    public SoundSpecifier PrintSound = new SoundPathSpecifier("/Audio/Machines/printer.ogg");

    [DataField]
    public SoundSpecifier ScanSound = new SoundPathSpecifier("/Audio/Machines/scanning.ogg");

    [ViewVariables]
    [DataField]
    public Queue<RuMCPaperworkCopierPrintout> PrintingQueue { get; private set; } = new();

    [ViewVariables]
    [DataField]
    public float UseTimeoutRemaining;

    [ViewVariables]
    [DataField]
    public float UseTimeout = 2.6f;

    /// <summary>
    /// State of the copier's operation
    /// </summary>
    [ViewVariables]
    public float JobDuration;

    [DataField]
    public float ScanningTimeRemaining;

    /// <summary>
    /// How long it takes to copy a document
    /// </summary>
    [ViewVariables]
    [DataField]
    public float ScanningTime = 12.1f;

    [DataField]
    public float PrintingTimeRemaining;

    /// <summary>
    /// How long it takes to print
    /// </summary>
    [ViewVariables]
    [DataField]
    public float PrintingTime = 2.3f;

    /// <summary>
    /// Categories available in the copier
    /// </summary>
    [DataField(required: true)]
    public HashSet<RuMCPaperworkFormCategory> AllowedFormCategories = default!;

    [DataField]
    public ProtoId<RuMCPaperworkFormPrototype>? ChosenPaper = null;

    [DataField]
    public EntProtoId CopyPaperPrototype = "Paper";

    public RuMCPaperworkCopierPrintout? PendingCopy;
}

[DataDefinition]
public sealed partial class RuMCPaperworkCopierPrintout
{
    [DataField(required: true)]
    public string Name { get; private set; } = default!;

    [DataField(required: true)]
    public string Content { get; private set; } = default!;

    [DataField(required: true)]
    public EntProtoId PrototypeId { get; private set; } = default!;

    public RuMCPaperworkCopierPrintout(string content, string name, string prototypeId)
    {
        Content = content;
        Name = name;
        PrototypeId = prototypeId;
    }
}
