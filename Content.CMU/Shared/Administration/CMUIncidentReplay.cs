using System.Numerics;
using Content.Shared.Database;
using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared.Administration.Logs;

[Serializable, NetSerializable]
public readonly record struct CMUReplayCamera(int Map, int X, int Y);

[Serializable, NetSerializable]
public sealed class CMUReplayRequest(int round, int id, long offset = 0, int serial = 0, int follow = 0,
    CMUReplayCamera? camera = null, long? at = null) : EuiMessageBase
{
    public readonly int Round = round;
    public readonly int Id = id;
    public readonly long Offset = offset;
    public readonly int Serial = serial;
    public readonly int Follow = follow;
    public readonly CMUReplayCamera? Camera = camera;
    public readonly long? At = at;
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
    CMUIncidentScene? Scene, short? SceneAt, bool Live, bool ReferenceTerrain = false,
    CMUReplayLevel[]? Levels = null, CMUMapChange[]? Crossings = null)
{
    public int Start => (int) Math.Max(-CMUIncidentReplay.RadiusMs, First - Center);
    public int End => (int) Math.Min(CMUIncidentReplay.RadiusMs, Last - Center);
}

[Serializable, NetSerializable]
public readonly record struct CMUReplayLevel(int Map, int Depth);

[Serializable, NetSerializable]
public readonly record struct CMUMapChange(short Last, short First, int From, int To);

// Time relative to the page centre. Coordinates are 1/32 of a tile from the southwest corner.
[Serializable, NetSerializable]
public readonly record struct CMUMotionSample(short Millis, short X, short Y, byte Facing, bool Prone, byte Progress = 0);

[Serializable, NetSerializable]
public sealed record CMUHandChange(short Millis, CMUSceneGear[] Items);

[Serializable, NetSerializable]
public sealed record CMUPortraitChange(short Millis, CMUSceneActor Portrait);

[Serializable, NetSerializable]
public sealed record CMUReplayTrack(int Key, string Name, string Prototype, string? Doll, CMUMotionSample[] Samples,
    CMUHandChange[]? Hands = null, bool Vehicle = false, CMUBodyChange[]? Bodies = null, CMUHandChange[]? Worn = null,
    CMUPortraitChange[]? Portraits = null);

[Serializable, NetSerializable]
public enum CMUChatKind : byte
{
    None, Say, Whisper, Emote, RadioEmote, SubtleEmote, Radio
}

[Serializable, NetSerializable]
public sealed record CMUReplayCue(int Id, short Millis, LogType Type, LogImpact Impact, string Message, ushort[] Cells,
    int Actor = 0, ushort? Source = null, ushort? Target = null, CMURecordedSpeech? Speech = null, string? Tool = null,
    float? Damage = null, CMUChatKind Chat = CMUChatKind.None,
    Vector2? From = null, Vector2? To = null, int TargetTrack = 0);

[Serializable, NetSerializable]
public readonly record struct CMUFlightSample(short Millis, short X, short Y, byte Facing = 0);

[Serializable, NetSerializable]
public sealed record CMUFlight(string Prototype, CMUFlightSample[] Samples);

[Serializable, NetSerializable]
public readonly record struct CMUMuzzleFlash(short Millis, string Prototype, int Shooter, Vector2 Position,
    Vector2 Offset, float Rotation);

[Serializable, NetSerializable]
public sealed record CMUIncidentReplay(CMUReplayTrack[] Tracks, CMUReplayCue[] Cues, bool Limited, CMUReplayWindow? Window = null, bool Failed = false, CMUFlight[]? Flights = null,
    CMUListening? Listening = null, CMUFloorItem[]? Ground = null, CMUMuzzleFlash[]? Flashes = null)
{
    public const int MapRadius = 13;
    public const int MapWidth = MapRadius * 2 + 1;
    public const int RadiusMs = 6000;
    public const int PageStepMs = 10000;
    public const int SampleMs = 200;
    public const int MaxMotionGapMs = 350;
    public const int MaxTracks = 96;
    public const int MaxCues = 96;
}

[Serializable, NetSerializable]
public sealed record CMUFloorItem(string Prototype, string Name, short X, short Y, byte Facing, short Start, short End);

[Serializable, NetSerializable]
public sealed record CMUListening(int Track, CMUHeardLine[] Lines, CMURadioChange[] Radios);

[Serializable, NetSerializable]
public sealed record CMUHeardLine(long Id, long At, CMUChatKind Kind, string Text, string? Channel, string? Accent);

[Serializable, NetSerializable]
public sealed record CMURadioChange(long At, CMURadioState? Radio, CMURadioState? Pack = null);

[Serializable, NetSerializable]
public sealed record CMURadioState(string Name, bool Off, string? Enabled = null, string? Muted = null);
