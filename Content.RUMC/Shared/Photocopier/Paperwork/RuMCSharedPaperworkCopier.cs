using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.RuMC.Photocopier.Paperwork;

[Serializable, NetSerializable]
public enum RuMCPaperworkCopierUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public enum RuMCPaperworkCopierStage : byte
{
    Idle,
    Scanning,
    Printing,
    Cooldown,
}

[Serializable, NetSerializable]
public sealed class RuMCPaperworkCopierUiState : BoundUserInterfaceState
{
    public bool CanPrint { get; }
    public bool IsPowered { get; }
    public RuMCPaperworkCopierStage Stage { get; }

    public float BusyRemaining { get; }
    public float BusyTotal { get; }

    public string? InsertedPaperName { get; }
    public string? InsertedPaperContent { get; }
    public ProtoId<RuMCPaperworkFormPrototype>? ChosenForm { get; }
    public HashSet<RuMCPaperworkFormCategory> AllowedFormCategories { get; }

    public bool IsPaperInserted => InsertedPaperName != null;

    public RuMCPaperworkCopierUiState(
        bool canPrint,
        bool isPowered,
        RuMCPaperworkCopierStage stage,
        float busyRemaining,
        float busyTotal,
        string? insertedPaperName,
        string? insertedPaperContent,
        ProtoId<RuMCPaperworkFormPrototype>? chosenForm,
        HashSet<RuMCPaperworkFormCategory> allowedFormCategories)
    {
        CanPrint = canPrint;
        IsPowered = isPowered;
        Stage = stage;
        BusyRemaining = busyRemaining;
        BusyTotal = busyTotal;
        InsertedPaperName = insertedPaperName;
        InsertedPaperContent = insertedPaperContent;
        ChosenForm = chosenForm;
        AllowedFormCategories = allowedFormCategories;
    }
}

[Serializable, NetSerializable]
public sealed class RuMCPaperworkCopierChoseFormMessage : BoundUserInterfaceMessage
{
    public readonly ProtoId<RuMCPaperworkFormPrototype> PaperworkForm;

    public RuMCPaperworkCopierChoseFormMessage(ProtoId<RuMCPaperworkFormPrototype> paperworkForm)
    {
        PaperworkForm = paperworkForm;
    }
}

[Serializable, NetSerializable]
public sealed class RuMCPaperworkCopierPrintMessage : BoundUserInterfaceMessage
{
    public readonly RuMCPaperworkCopierMode Mode;

    public RuMCPaperworkCopierPrintMessage(RuMCPaperworkCopierMode mode)
    {
        Mode = mode;
    }
}

[Serializable, NetSerializable]
public enum RuMCPaperworkCopierMode : byte
{
    Copy,
    Print,
}

/// <summary>
/// Categories
/// </summary>
[Serializable, NetSerializable]
public enum RuMCPaperworkFormCategory : byte
{
    UA,
    UPP,
    TWE,
    UN,
    WeY,
    CLF,
    Colony,
    Global,
}
