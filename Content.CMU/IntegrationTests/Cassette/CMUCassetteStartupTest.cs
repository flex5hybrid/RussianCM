using Content.Client.CMU14.Cassette;
using Content.Shared.CMU14.Cassette;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Cassette;

[TestFixture]
public sealed class CMUCassetteStartupTest
{
    [Test]
    public void EarlyCacheRequestGetsAReplyBeforeClientSystemsStart()
    {
        var systems = new EntitySystemManager();
        var request = new CMUCassetteTrackCacheRequestMsg { RequestId = Guid.NewGuid() };

        var reply = CMUDynamicCassetteSystem.TrackCacheReply(systems, request);

        Assert.That(reply.RequestId, Is.EqualTo(request.RequestId));
        Assert.That(reply.TrackIds, Is.Empty);
    }
}
