using Robust.Shared.Serialization;

namespace Content.Shared._RuMC.Photocopier.Paperwork;

[Serializable, NetSerializable]
public enum RuMCPaperworkCopierVisuals : byte
{
    VisualState,
}

[Serializable, NetSerializable]
public enum RuMCPaperworkCopierVisualState : byte
{
    Normal,
    Scanning,
    Printing
}
