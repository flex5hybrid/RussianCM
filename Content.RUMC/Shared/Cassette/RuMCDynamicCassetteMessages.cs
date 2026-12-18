using System.Text;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._RuMC14.Cassette;

public enum RuMCCassetteUploadStatus : byte
{
    Success,
    InvalidEntity,
    OutOfRange,
    CassetteFull,
    InvalidFile,
    RoundStorageFull,
    UserStorageFull,
    InvalidPermit,
    RateLimited,
}

public sealed class RuMCCassetteUploadPermitRequestMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public NetEntity Cassette;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Cassette = buffer.ReadNetEntity();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Cassette);
    }
}

public sealed class RuMCCassetteUploadPermitMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public Guid Permit;
    public NetEntity Cassette;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Permit = buffer.ReadGuid();
        Cassette = buffer.ReadNetEntity();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Permit);
        buffer.Write(Cassette);
    }
}

public sealed class RuMCCassetteUploadStartMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableOrdered;

    public Guid Permit;
    public string Title = string.Empty;
    public int TotalBytes;

    public override int EstimateBufferSize() => 24 + Encoding.UTF8.GetByteCount(Title);

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Permit = buffer.ReadGuid();
        Title = ReadBoundedString(buffer, RuMCDynamicCassetteLimits.MaxTitleBytes);
        TotalBytes = buffer.ReadVariableInt32();
        if (TotalBytes <= 0 || TotalBytes > RuMCDynamicCassetteLimits.MaxTrackBytes)
            throw new InvalidOperationException($"Cassette payload length {TotalBytes} exceeds the limit {RuMCDynamicCassetteLimits.MaxTrackBytes}.");
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Permit);
        WriteBoundedString(buffer, Title, RuMCDynamicCassetteLimits.MaxTitleBytes);
        if (TotalBytes <= 0 || TotalBytes > RuMCDynamicCassetteLimits.MaxTrackBytes)
            throw new InvalidOperationException($"Cassette payload length {TotalBytes} exceeds the limit {RuMCDynamicCassetteLimits.MaxTrackBytes}.");
        buffer.WriteVariableInt32(TotalBytes);
    }

    internal static byte[] ReadBoundedBytes(NetIncomingMessage buffer, int maximum)
    {
        var length = buffer.ReadVariableInt32();
        if (length < 0 || length > maximum)
            throw new InvalidOperationException($"Cassette payload length {length} exceeds the limit {maximum}.");

        buffer.AssertAtLeastSize(length);
        return buffer.ReadBytes(length);
    }

    internal static void WriteBoundedBytes(NetOutgoingMessage buffer, ReadOnlySpan<byte> data, int maximum)
    {
        if (data.Length > maximum)
            throw new InvalidOperationException($"Cassette payload length {data.Length} exceeds the limit {maximum}.");

        buffer.WriteVariableInt32(data.Length);
        buffer.Write(data);
    }

    internal static string ReadBoundedString(NetIncomingMessage buffer, int maximumBytes)
    {
        var bytes = ReadBoundedBytes(buffer, maximumBytes);
        if (!RuMCDynamicCassetteLimits.IsValidUtf8(bytes))
            throw new InvalidOperationException("Cassette title contains invalid UTF-8.");

        return Encoding.UTF8.GetString(bytes);
    }

    internal static void WriteBoundedString(NetOutgoingMessage buffer, string value, int maximumBytes)
    {
        if (!RuMCDynamicCassetteLimits.IsTitleValid(value))
            throw new InvalidOperationException("Cassette title is invalid.");

        var bytes = Encoding.UTF8.GetBytes(value);
        WriteBoundedBytes(buffer, bytes, maximumBytes);
    }
}

public sealed class RuMCCassetteUploadChunkMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableOrdered;

    public Guid Permit;
    public int Offset;
    public byte[] Data = Array.Empty<byte>();

    public override int EstimateBufferSize() => 26 + Data.Length;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Permit = buffer.ReadGuid();
        Offset = buffer.ReadVariableInt32();
        Data = RuMCCassetteUploadStartMsg.ReadBoundedBytes(buffer, RuMCDynamicCassetteLimits.MaxUploadChunkBytes);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Permit);
        buffer.WriteVariableInt32(Offset);
        RuMCCassetteUploadStartMsg.WriteBoundedBytes(buffer, Data, RuMCDynamicCassetteLimits.MaxUploadChunkBytes);
    }
}

public sealed class RuMCCassetteTrackDataMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableUnordered;

    public Guid TrackId;
    public byte[] Data = Array.Empty<byte>();

    public override int EstimateBufferSize() => 21 + Data.Length;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        TrackId = buffer.ReadGuid();
        Data = RuMCCassetteUploadStartMsg.ReadBoundedBytes(buffer, RuMCDynamicCassetteLimits.MaxTrackBytes);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(TrackId);
        RuMCCassetteUploadStartMsg.WriteBoundedBytes(buffer, Data, RuMCDynamicCassetteLimits.MaxTrackBytes);
    }
}

public sealed class RuMCCassetteTrackCacheRequestMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public Guid RequestId;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        RequestId = buffer.ReadGuid();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(RequestId);
    }
}

public sealed class RuMCCassetteTrackCacheMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public Guid RequestId;
    public Guid[] TrackIds = Array.Empty<Guid>();

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        RequestId = buffer.ReadGuid();
        var count = buffer.ReadByte();
        if (count > RuMCDynamicCassetteLimits.MaxTracksPerRound)
            throw new InvalidOperationException($"Cassette track cache count {count} exceeds the limit {RuMCDynamicCassetteLimits.MaxTracksPerRound}.");

        buffer.AssertAtLeastSize(count * 16);
        TrackIds = new Guid[count];
        for (var i = 0; i < count; i++)
            TrackIds[i] = buffer.ReadGuid();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        if (TrackIds.Length > RuMCDynamicCassetteLimits.MaxTracksPerRound)
            throw new InvalidOperationException($"Cassette track cache count {TrackIds.Length} exceeds the limit {RuMCDynamicCassetteLimits.MaxTracksPerRound}.");

        buffer.Write(RequestId);
        buffer.Write((byte) TrackIds.Length);
        foreach (var trackId in TrackIds)
            buffer.Write(trackId);
    }
}

public sealed class RuMCCassetteUploadResultMsg : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public RuMCCassetteUploadStatus Status;
    public Guid TrackId;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Status = (RuMCCassetteUploadStatus) buffer.ReadByte();
        TrackId = buffer.ReadGuid();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write((byte) Status);
        buffer.Write(TrackId);
    }
}
