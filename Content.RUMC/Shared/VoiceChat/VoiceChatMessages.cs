using System.IO;
using System.Text;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._RuCM.VoiceChat;

public enum SpeechLevel : byte { Normal, Whisper, Shout }

public enum VoiceRoute : byte
{
    Local,
    Radio,
    MicrophoneCheck,
    Hive,
    Ooc,
}

public enum VoiceStatus : byte
{
    Unverified,
    Verified,
    NoRadio,
    RadioUnavailable,
}

public static class VoiceFormat
{
    public const int SampleRate = 48000;
    public const int FrameSamples = 960;
    public const double FrameSeconds = (double) FrameSamples / SampleRate;
    public const int MaxPacketSize = 400;
    public const float LocalRange = 10f;
    public const float WhisperRange = 3f;
    public const float ShoutRange = 18f;

    public static float Range(SpeechLevel speech) => speech switch
    {
        SpeechLevel.Whisper => WhisperRange,
        SpeechLevel.Shout => ShoutRange,
        _ => LocalRange,
    };

    public static float SpeechGain(SpeechLevel speech) => speech switch
    {
        SpeechLevel.Whisper => 0.46f,
        SpeechLevel.Shout => 1.4f,
        _ => 1f,
    };

    public static float PriorityGain(int strongest, int speaker) =>
        MathF.Max(0.25f, MathF.Pow(0.64f, Math.Max(0, strongest - speaker)));

    // Matches the server's existing per-session burst budget.
    public const int InputBufferFrames = 8;
    public const int PreRollFrames = 3;
    // Leave four frames of cadence headroom for a receiver running at 15 FPS.
    public const int PlaybackBufferFrames = InputBufferFrames + 4;

    public static float GetSignalLevel(ReadOnlySpan<short> samples) => VoiceSignalLevel.Measure(samples).Rms;
}

/// <summary>A single 20 ms Opus packet. Media loss must never stall commands or later speech.</summary>
public abstract class VoiceFrameMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Entity;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.Unreliable;

    public SpeechLevel Speech;
    public VoiceRoute Route;
    public ushort Sequence;
    public ushort Stream;
    public byte[] Audio = [];

    protected void ReadFrame(NetIncomingMessage buffer)
    {
        Route = (VoiceRoute) buffer.ReadByte();
        Speech = (SpeechLevel) buffer.ReadByte();
        if (!Enum.IsDefined(Speech))
            throw new InvalidDataException("Invalid speech level.");
        Sequence = buffer.ReadUInt16();
        Stream = buffer.ReadUInt16();
        var length = buffer.ReadUInt16();
        if (length is 0 or > VoiceFormat.MaxPacketSize)
            throw new InvalidDataException("Invalid voice frame length.");
        buffer.AssertAtLeastSize(length);
        Audio = buffer.ReadBytes(length);
    }

    protected void WriteFrame(NetOutgoingMessage buffer)
    {
        buffer.Write((byte) Route);
        buffer.Write((byte) Speech);
        buffer.Write(Sequence);
        buffer.Write(Stream);
        buffer.Write((ushort) Audio.Length);
        buffer.Write(Audio);
    }
}

public sealed class MsgVoiceUpload : VoiceFrameMessage
{
    public string RadioChannel = "";

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        ReadFrame(buffer);
        if (Route != VoiceRoute.Radio)
            return;

        var length = buffer.ReadByte();
        if (length > 96)
            throw new InvalidDataException("Invalid voice radio channel length.");
        buffer.AssertAtLeastSize(length);
        RadioChannel = Encoding.UTF8.GetString(buffer.ReadBytes(length));
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        WriteFrame(buffer);
        if (Route != VoiceRoute.Radio)
            return;

        var channel = Encoding.UTF8.GetBytes(RadioChannel);
        if (channel.Length > 96)
            channel = [];
        buffer.Write((byte) channel.Length);
        buffer.Write(channel);
    }
}

public sealed class MsgVoicePlayback : VoiceFrameMessage
{
    public Guid Speaker;
    public NetEntity Entity;
    public string Name = "";
    public string ChannelName = "";
    public byte Priority;
    public byte Gain;
    public bool Muffled;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        ReadFrame(buffer);
        Speaker = buffer.ReadGuid();
        Entity = buffer.ReadNetEntity();
        Name = buffer.ReadString();
        ChannelName = buffer.ReadString();
        Priority = buffer.ReadByte();
        Gain = buffer.ReadByte();
        Muffled = buffer.ReadByte() != 0;
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        WriteFrame(buffer);
        buffer.Write(Speaker);
        buffer.Write(Entity);
        buffer.Write(Name);
        buffer.Write(ChannelName);
        buffer.Write(Priority);
        buffer.Write(Gain);
        buffer.Write((byte) (Muffled ? 1 : 0));
    }
}

public sealed class MsgVoiceStatus : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public VoiceStatus Status;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Status = (VoiceStatus) buffer.ReadByte();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write((byte) Status);
    }
}
