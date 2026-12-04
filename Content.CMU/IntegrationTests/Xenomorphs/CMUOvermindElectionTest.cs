using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Overmind;
using Content.Shared.StepTrigger.Systems;
using Robust.Server.GameObjects;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUOvermindElectionTest : GameTest
{
    [Test]
    public async Task PopperCannotStandForOvermind()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hive = SSpawnAtPosition("CMUPathogenHive", map.GridCoords);
            var core = SSpawnAtPosition("CMU14PathogenOvermindCore", map.GridCoords);
            var popper = SSpawnAtPosition("CMU14XenoPopper", map.GridCoords);
            var neo = SSpawnAtPosition("CMU14XenoNeomorph", map.GridCoords);
            var hives = SEntMan.System<SharedXenoHiveSystem>();
            foreach (var member in new[] { core, popper, neo })
                hives.SetHive(member, hive);

            var ui = SEntMan.System<UserInterfaceSystem>();
            foreach (var candidate in new[] { popper, neo })
            {
                var step = new StepTriggerAttemptEvent { Source = core, Tripper = candidate };
                SEntMan.EventBus.RaiseLocalEvent(core, ref step);
                Assert.That(step.Continue, Is.EqualTo(candidate == neo));

                SEntMan.EventBus.RaiseLocalEvent(core, new BlightCoreAcceptMessage
                {
                    Actor = candidate,
                    Candidate = SEntMan.GetNetEntity(candidate),
                });
                Assert.That(ui.TryGetUiState<BlightCoreVoteBuiState>(neo, BlightCoreUiKey.Vote, out _),
                    Is.EqualTo(candidate == neo));
            }
        });
    }
}
