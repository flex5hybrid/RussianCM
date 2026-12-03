using Content.IntegrationTests.Fixtures;
using Content.Shared.Actions;
using Content.Shared.CMU14.Marines.Orders;
using Content.Shared.Roles;

namespace Content.IntegrationTests.CMU14.Round;

[TestFixture]
public sealed class SilenceOrderRoleTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [TestCase("AU14JobGOVFORPlatCo")]
    [TestCase("AU14JobOPFORPlatCo")]
    [TestCase("AU14JobGOVFORPlatCoCMBCIU")]
    [TestCase("AU14JobGOVFORPlatCoRMC")]
    [TestCase("AU14JobGOVFORPlatCoUPP")]
    [TestCase("AU14JobGOVFORPlatCoWYPMC")]
    public async Task PlatoonCommanderGetsSilenceAction(string jobId)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var commander = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            try
            {
                SEntMan.AddComponents(commander, SProtoMan.Index<JobPrototype>(jobId).RoundComponents);

                // RuMC edit start: no silence action
                Assert.That(SEntMan.HasComponent<AU14SilenceOrderAbilityComponent>(commander), Is.True,
                    $"{jobId} was not granted the Silence order.");
                // RuMC edit end
            }
            finally
            {
                SEntMan.DeleteEntity(commander);
            }
        });
    }
}
