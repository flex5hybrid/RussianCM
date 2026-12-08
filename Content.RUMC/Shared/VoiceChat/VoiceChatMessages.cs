using System.IO;
using System.Text;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._RuCM.VoiceChat;

public enum VoiceRoute : byte
{
    Local,
    Radio,
    MicrophoneCheck,
    Hive,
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
    public const float MicThreshold = 0.008f;

    public static float GetSignalLevel(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
            return 0;

        // Remove DC before measuring. A stuck or biased input isn't a microphone signal.
        double sum = 0;
        double squares = 0;
        foreach (var sample in samples)
        {
            var value = sample / 32768.0;
            sum += value;
            squares += value * value;
        }

        var mean = sum / samples.Length;
        return (float) Math.Sqrt(Math.Max(0, squares / samples.Length - mean * mean));
    }
}

/// <summary>A single 20 ms Opus packet. Media loss must never stall commands or later speech.</summary>
public abstract class VoiceFrameMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Entity;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.Unreliable;

    public VoiceRoute Route;
    public ushort Sequence;
    public ushort Stream;
    public byte[] Audio = [];

    protected void ReadFrame(NetIncomingMessage buffer)
    {
        Route = (VoiceRoute) buffer.ReadByte();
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
    public byte Gain;
    public bool Muffled;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        ReadFrame(buffer);
        Speaker = buffer.ReadGuid();
        Entity = buffer.ReadNetEntity();
        Name = buffer.ReadString();
        ChannelName = buffer.ReadString();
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
