using Content.Shared.Objectives;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Utility; // CMU14: lore primer pictures

namespace Content.Shared.CharacterInfo;

[Serializable, NetSerializable]
public sealed class RequestCharacterInfoEvent : EntityEventArgs
{
    public readonly NetEntity NetEntity;

    public RequestCharacterInfoEvent(NetEntity netEntity)
    {
        NetEntity = netEntity;
    }
}

[Serializable, NetSerializable]
public sealed class CharacterInfoEvent : EntityEventArgs
{
    public readonly NetEntity NetEntity;
    public readonly ProtoId<JobPrototype>? Job;
    public readonly string JobTitle;
    public readonly Dictionary<string, List<ObjectiveInfo>> Objectives;
    public readonly string? Briefing;
    public readonly List<string> LorePrimerLines;
    public readonly SpriteSpecifier? LorePrimerImage; // CMU14: lore primer pictures
    public readonly List<SpriteSpecifier> LorePrimerLogos; // CMU14: lore primer pictures

    public CharacterInfoEvent(
        NetEntity netEntity,
        Dictionary<string, List<ObjectiveInfo>> objectives,
        string? briefing,
        ProtoId<JobPrototype>? job,
        string jobTitle,
        List<string> lorePrimerLines,
        SpriteSpecifier? lorePrimerImage = null, // CMU14: lore primer pictures
        List<SpriteSpecifier>? lorePrimerLogos = null) // CMU14: lore primer pictures
    {
        NetEntity = netEntity;
        Objectives = objectives;
        Briefing = briefing;
        Job = job;
        JobTitle = jobTitle;
        LorePrimerLines = lorePrimerLines;
        LorePrimerImage = lorePrimerImage; // CMU14: lore primer pictures
        LorePrimerLogos = lorePrimerLogos ?? new(); // CMU14: lore primer pictures
    }
}
