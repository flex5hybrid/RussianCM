using Content.Shared.Database;
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration.Logs;

[Serializable, NetSerializable]
public sealed class CMUReplayRequest(int round, int id) : EuiMessageBase
{
    public readonly int Round = round;
    public readonly int Id = id;
}

[Serializable, NetSerializable]
public sealed class CMUReplayReply(int round, int id, CMUIncidentReplay replay) : EuiMessageBase
{
    public readonly int Round = round;
    public readonly int Id = id;
    public readonly CMUIncidentReplay Replay = replay;
}

// Time relative to the selected event. Coordinates are 1/32 of a tile from the southwest corner.
[Serializable, NetSerializable]
public readonly record struct CMUMotionSample(short Millis, short X, short Y, byte Facing, bool Prone);

[Serializable, NetSerializable]
public sealed record CMUReplayTrack(int Key, string Name, string Prototype, string? Doll, CMUMotionSample[] Samples);

[Serializable, NetSerializable]
public sealed record CMUReplayCue(int Id, short Millis, LogType Type, LogImpact Impact, string Message, byte[] Cells);

[Serializable, NetSerializable]
public sealed record CMUIncidentReplay(CMUReplayTrack[] Tracks, CMUReplayCue[] Cues, bool Limited)
{
    public const int RadiusMs = 6000;
    public const int SampleMs = 200;
    public const int MaxTracks = 40;
    public const int MaxCues = 48;
}
