using System;
using System.Collections.Generic;
using System.IO;
using Content.Shared.Administration;
using Content.Shared.Chat;
using Content.Shared._RuMC14.Cassette; // RuCM edit
using Content.Shared.Eui;
using Content.Shared.Mapping;
using Content.Shared.Players;
using Content.Shared.Players.JobWhitelist;
using Content.Shared.Players.PlayTimeTracking;
using Content.Shared.Preferences;
using Content.Shared._RMC14.LinkAccount;
using Content.Shared._RMC14.Mentor;
using Content.Shared._RMC14.PlayTimeTracking;
using Lidgren.Network;
using Moq;
using NUnit.Framework;
using Robust.Shared.Network;
using Robust.Shared.Network.Messages;
using Robust.Shared.Serialization;
using Robust.Shared.Utility;

namespace Content.Tests.CMU14.Networking;

[TestFixture]
public sealed class CMUNetworkMessageBoundsTest
{
    private const int ClaimedLength = 1024 * 1024;

    private static IEnumerable<TestCaseData> TruncatedMessages()
    {
        yield return Case(new MsgConCompletion(), prefix: b => b.Write(0));
        yield return Case(new MsgUpdateAdminStatus());
        yield return Case(new MsgChatMessage());
        yield return Case(new MsgDeleteChatMessagesBy(), fixedLength: true, prefix: b => b.Write(0));
        yield return Case(new MsgEuiMessage(), prefix: b => b.Write(1u));
        yield return Case(new MsgEuiState(), prefix: b => b.Write(1u));
        yield return Case(new MsgJobWhitelist());
        yield return Case(new MsgRoleBans());
        yield return Case(new MsgRoleBans(), prefix: b => b.WriteVariableInt32(0), suffix: "AntagBans");
        yield return Case(new MsgPlayTime());
        yield return Case(new MsgUpdateCharacter(), prefix: b => b.Write(0));
        yield return Case(new LinkAccountStatusMsg(), prefix: b =>
        {
            b.Write(true);
            b.WritePadBits();
        });
        yield return Case(new RMCPatronListMsg());
        yield return Case(new MentorMessagesReceivedMsg(), fixedLength: true);
        yield return Case(new RMCExcludedTimersMsg());
        yield return Case(new MappingMapDataMessage(), prefix: b => b.WriteVariableInt32(1));
        // RuCM edit Start: cassette network messages
        yield return Case(new RuMCCassetteUploadStartMsg(), prefix: b => b.Write(Guid.Empty.ToByteArray()), suffix: "Title");
        yield return Case(new RuMCCassetteUploadChunkMsg(), prefix: b =>
        {
            b.Write(Guid.Empty.ToByteArray());
            b.WriteVariableInt32(0);
        }, suffix: "Audio");
        yield return Case(new RuMCCassetteTrackDataMsg(), prefix: b => b.Write(Guid.Empty.ToByteArray()));
        yield return Case(new RuMCCassetteTrackCacheMsg(), prefix: b =>
        {
            b.Write(Guid.Empty.ToByteArray());
            b.Write(byte.MaxValue);
        });
        // RuCM edit End
    }

    [TestCaseSource(nameof(TruncatedMessages))]
    public void TruncatedLengthIsRejectedBeforeAllocation(NetMessage message, NetIncomingMessage buffer)
    {
        // ReadFromBuffer must reject the length before allocating its claimed payload.
        // Keep the claim finite so a regressed test cannot exhaust the test process.
        Exception? error = null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            message.ReadFromBuffer(buffer, null!);
        }
        catch (Exception exception)
        {
            error = exception;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.TypeOf<InvalidOperationException>());
            Assert.That(allocated, Is.LessThan(ClaimedLength / 2),
                "Reject malformed lengths before allocating a payload or collection.");
        });
    }

    [Test]
    public void NegativeCollectionLengthIsRejected()
    {
        var buffer = Incoming();
        buffer.WriteVariableInt32(-1);
        Assert.Throws<InvalidOperationException>(() => new MsgRoleBans().ReadFromBuffer(buffer, null!));
    }

    [Test]
    public void ValidCollectionsRoundTripIncludingUnalignedMentorMessages()
    {
        var roles = new MsgRoleBans();
        roles.JobBans.Add("Marine");
        roles.AntagBans.Add("Traitor");
        var receivedRoles = RoundTrip(roles, new MsgRoleBans());
        Assert.That(receivedRoles.JobBans, Is.EqualTo(roles.JobBans));
        Assert.That(receivedRoles.AntagBans, Is.EqualTo(roles.AntagBans));

        var mentors = new MentorMessagesReceivedMsg { IsHistory = true };
        var destination = new NetUserId(Guid.Parse("b15a7c70-c0ea-4934-a01c-f61425aaa274"));
        var time = new DateTime(2026, 11, 5, 0, 0, 0, DateTimeKind.Utc);
        mentors.Messages.Add(new MentorMessage(destination, "", null, "", "", time, false, false, true));
        mentors.Messages.Add(new MentorMessage(destination, "Marine", destination, "Mentor", "Help", time, true, false, false));
        var receivedMentors = RoundTrip(mentors, new MentorMessagesReceivedMsg());
        Assert.That(receivedMentors.Messages, Is.EqualTo(mentors.Messages));
        Assert.That(receivedMentors.IsHistory, Is.True);

        // RuCM edit Start: cassette cache round-trip
        var cache = new RuMCCassetteTrackCacheMsg
        {
            RequestId = Guid.Parse("f5bb8042-a3b2-491e-8161-315c31ab1343"),
            TrackIds = new[]
            {
                Guid.Parse("5d5ae21f-61de-4b88-845e-7bf8d1271f0d"),
                Guid.Parse("e2bf70f3-22fa-4607-bf64-7c60ec7c297f"),
            },
        };
        var receivedCache = RoundTrip(cache, new RuMCCassetteTrackCacheMsg());
        Assert.Multiple(() =>
        {
            Assert.That(receivedCache.RequestId, Is.EqualTo(cache.RequestId));
            Assert.That(receivedCache.TrackIds, Is.EqualTo(cache.TrackIds));
        });
        // RuCM edit End
    }

    // RuCM edit Start: cassette transfer coverage
    [Test]
    public void CassetteTransferMessagesUseBoundedOrderedUploads()
    {
        var permit = Guid.Parse("4e15d9a8-a8d5-4f84-b4f6-61ce78ea26cb");
        var start = new RuMCCassetteUploadStartMsg
        {
            Permit = permit,
            Title = "Трек",
            TotalBytes = RuMCDynamicCassetteLimits.MaxUploadChunkBytes,
        };
        var receivedStart = RoundTrip(start, new RuMCCassetteUploadStartMsg());

        var data = new byte[RuMCDynamicCassetteLimits.MaxUploadChunkBytes];
        data[^1] = 42;
        var chunk = new RuMCCassetteUploadChunkMsg
        {
            Permit = permit,
            Offset = 0,
            Data = data,
        };
        var receivedChunk = RoundTrip(chunk, new RuMCCassetteUploadChunkMsg());
        var trackId = Guid.Parse("a057f84f-215e-4730-864f-a15105f578d4");
        var ready = new RuMCCassetteTrackReadyMsg { TrackId = trackId };
        var receivedReady = RoundTrip(ready, new RuMCCassetteTrackReadyMsg());

        Assert.Multiple(() =>
        {
            Assert.That(start.DeliveryMethod, Is.EqualTo(NetDeliveryMethod.ReliableOrdered));
            Assert.That(chunk.DeliveryMethod, Is.EqualTo(NetDeliveryMethod.ReliableOrdered));
            Assert.That(new RuMCCassetteTrackDataMsg().DeliveryMethod,
                Is.EqualTo(NetDeliveryMethod.ReliableUnordered));
            Assert.That(ready.DeliveryMethod, Is.EqualTo(NetDeliveryMethod.ReliableOrdered));
            Assert.That(receivedStart.Permit, Is.EqualTo(permit));
            Assert.That(receivedStart.Title, Is.EqualTo(start.Title));
            Assert.That(receivedStart.TotalBytes, Is.EqualTo(start.TotalBytes));
            Assert.That(receivedChunk.Permit, Is.EqualTo(permit));
            Assert.That(receivedChunk.Offset, Is.Zero);
            Assert.That(receivedChunk.Data, Is.EqualTo(data));
            Assert.That(receivedReady.TrackId, Is.EqualTo(trackId));
        });
    }
    // RuCM edit End

    [Test]
    public void ExactLengthPayloadReachesDeserializer()
    {
        var buffer = Incoming();
        buffer.Write(7u);
        buffer.WriteVariableInt32(3);
        buffer.Write(new byte[] { 10, 20, 30 });
        var expected = new CloseEuiMessage();
        var serializer = new Mock<IRobustSerializer>(MockBehavior.Strict);
        serializer.Setup(s => s.Deserialize<EuiMessageBase>(It.IsAny<Stream>()))
            .Returns((Stream stream) =>
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                Assert.That(copy.ToArray(), Is.EqualTo(new byte[] { 10, 20, 30 }));
                return expected;
            });

        var message = new MsgEuiMessage();
        message.ReadFromBuffer(buffer, serializer.Object);
        Assert.That(message.Id, Is.EqualTo(7));
        Assert.That(message.Message, Is.SameAs(expected));
        serializer.VerifyAll();
    }

    [Test]
    public void MapLengthHintDoesNotAllocateBeforeDecompression()
    {
        var buffer = CompressedMap(ClaimedLength);

        Exception? error = null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            new MappingMapDataMessage().ReadFromBuffer(buffer, null!);
        }
        catch (Exception exception)
        {
            error = exception;
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Multiple(() =>
        {
            Assert.That(error, Is.TypeOf<InvalidOperationException>());
            Assert.That(allocated, Is.LessThan(ClaimedLength / 2));
        });
    }

    [Test]
    public void ValidCompressedMapReachesDeserializer()
    {
        var expected = "map data";
        var serializer = new Mock<IRobustSerializer>(MockBehavior.Strict);
        serializer.Setup(s => s.DeserializeDirect(
            It.Is<Stream>(stream => stream.Length == 3 && stream.Position == 0), out expected));
        var message = new MappingMapDataMessage();
        message.ReadFromBuffer(CompressedMap(3), serializer.Object);

        Assert.That(message.Yml, Is.EqualTo(expected));
        serializer.VerifyAll();
    }

    private static NetIncomingMessage CompressedMap(int claimedLength)
    {
        var data = new byte[] { 10, 20, 30 };
        var compressed = new byte[ZStd.CompressBound(data.Length)];
        var compressedLength = ZStd.Compress(compressed, data);
        var buffer = Incoming();
        buffer.WriteVariableInt32(claimedLength);
        buffer.WriteVariableInt32(compressedLength);
        buffer.Write(compressed, 0, compressedLength);
        return buffer;
    }

    private static TestCaseData Case(NetMessage message, bool fixedLength = false,
        Action<NetIncomingMessage>? prefix = null, string suffix = "")
    {
        var buffer = Incoming();
        prefix?.Invoke(buffer);
        if (fixedLength)
            buffer.Write(ClaimedLength);
        else
            buffer.WriteVariableInt32(ClaimedLength);
        return new TestCaseData(message, buffer)
            .SetName($"TruncatedLengthIsRejectedBeforeAllocation_{message.GetType().Name}{suffix}");
    }

    private static T RoundTrip<T>(T sent, T received) where T : NetMessage
    {
        var outgoing = (NetOutgoingMessage) Activator.CreateInstance(typeof(NetOutgoingMessage), nonPublic: true)!;
        sent.WriteToBuffer(outgoing, null!);
        var incoming = Incoming();
        incoming.Data = outgoing.Data;
        incoming.LengthBits = outgoing.LengthBits;
        received.ReadFromBuffer(incoming, null!);
        return received;
    }

    private static NetIncomingMessage Incoming()
    {
        // Lidgren constructors are internal; use its real buffer without opening a socket.
        return (NetIncomingMessage) Activator.CreateInstance(typeof(NetIncomingMessage), nonPublic: true)!;
    }
}
