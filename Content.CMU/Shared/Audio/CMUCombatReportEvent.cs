using Robust.Shared.Audio;
using Robust.Shared.Map;
using Robust.Shared.Serialization;

namespace Content.Shared.CMU14.Audio;

public enum CMUReportKind : byte
{
    Light,
    Rifle,
    Heavy,
    Blast,
    Shell,
}

/// <summary>The origin is on the receiving map, even for a blast on another floor.</summary>
[Serializable, NetSerializable]
public sealed class CMUCombatReportEvent(
    NetCoordinates origin,
    CMUReportKind kind,
    float near,
    float range,
    bool enclosed,
    byte levels,
    byte barriers,
    ResolvedSoundSpecifier? custom = null) : EntityEventArgs
{
    public readonly NetCoordinates Origin = origin;
    public readonly CMUReportKind Kind = kind;
    public readonly float Near = near;
    public readonly float Range = range;
    public readonly bool Enclosed = enclosed;
    public readonly byte Levels = levels;
    public readonly byte Barriers = barriers;
    public bool AcrossFloors => Levels != 0;
    public readonly ResolvedSoundSpecifier? Custom = custom;
}
