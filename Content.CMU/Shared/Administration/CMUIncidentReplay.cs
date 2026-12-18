using Content.Shared.Database;
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration.Logs;

[Serializable, NetSerializable]
public sealed class CMUReplayRequest(int round, int id, long offset = 0, int serial = 0, int follow = 0) : EuiMessageBase
{
    public readonly int Round = round;
    public readonly int Id = id;
    public readonly long Offset = offset;
    public readonly int Serial = serial;
    public readonly int Follow = follow;
}

[Serializable, NetSerializable]
public sealed class CMUReplayReply(int round, int id, CMUIncidentReplay replay, int serial = 0) : EuiMessageBase
{
    public readonly int Round = round;
    public readonly int Id = id;
    public readonly CMUIncidentReplay Replay = replay;
    public readonly int Serial = serial;
}

// Page offsets are relative to the original log. Samples and actions are relative to the page centre.
[Serializable, NetSerializable]
public sealed record CMUReplayWindow(long Center, long First, long Last, CMULogPoint Origin,
    CMUIncidentScene? Scene, short? SceneAt, bool Live)
{
    public int Start => (int) Math.Max(-CMUIncidentReplay.RadiusMs, First - Center);
    public int End => (int) Math.Min(CMUIncidentReplay.RadiusMs, Last - Center);
}

// Time relative to the page centre. Coordinates are 1/32 of a tile from the southwest corner.
[Serializable, NetSerializable]
public readonly record struct CMUMotionSample(short Millis, short X, short Y, byte Facing, bool Prone, byte Progress = 0);

[Serializable, NetSerializable]
public sealed record CMUHandChange(short Millis, CMUSceneGear[] Items);

[Serializable, NetSerializable]
public sealed record CMUReplayTrack(int Key, string Name, string Prototype, string? Doll, CMUMotionSample[] Samples,
    CMUHandChange[]? Hands = null, bool Vehicle = false, CMUBodyChange[]? Bodies = null);

[Serializable, NetSerializable]
public enum CMUChatKind : byte
{
    None, Say, Whisper, Emote, RadioEmote, SubtleEmote
}

[Serializable, NetSerializable]
public sealed record CMUReplayCue(int Id, short Millis, LogType Type, LogImpact Impact, string Message, byte[] Cells,
    int Actor = 0, byte? Source = null, byte? Target = null, CMURecordedSpeech? Speech = null, string? Tool = null,
    float? Damage = null, CMUChatKind Chat = CMUChatKind.None);

[Serializable, NetSerializable]
public readonly record struct CMUFlightSample(short Millis, short X, short Y);

[Serializable, NetSerializable]
public sealed record CMUFlight(string Prototype, CMUFlightSample[] Samples);

[Serializable, NetSerializable]
public sealed record CMUIncidentReplay(CMUReplayTrack[] Tracks, CMUReplayCue[] Cues, bool Limited, CMUReplayWindow? Window = null, bool Failed = false, CMUFlight[]? Flights = null)
{
    public const int MapRadius = 7;
    public const int MapWidth = MapRadius * 2 + 1;
    public const int RadiusMs = 6000;
    public const int PageStepMs = 10000;
    public const int SampleMs = 200;
    public const int MaxTracks = 40;
    public const int MaxCues = 96;
}
