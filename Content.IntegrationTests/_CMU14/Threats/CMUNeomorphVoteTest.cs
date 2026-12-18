using Content.Server.CMU14.Threats;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Threats;

[TestFixture]
public sealed class CMUNeomorphVoteTest
{
    [Test]
    public async Task NeomorphThreatsCannotBeVotedFor()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var votes = server.System<ThreatVoteSystem>();
            foreach (var threatId in new[] { "NeomorphsThreat", "NeomorphsThreatCF" })
            {
                var threat = prototypes.Index<ThreatPrototype>(threatId);
                Assert.That(votes.CanVoteForThreat(threat), Is.False, $"{threatId} can be voted for");
            }

            var xeno = prototypes.Index<ThreatPrototype>("XenoThreat");
            Assert.That(votes.CanVoteForThreat(xeno), Is.True);
        });

        await pair.CleanReturnAsync();
    }
}
