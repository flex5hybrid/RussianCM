using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Barricade;
using Content.Shared._RMC14.Dropship.Weapon;
using Content.Shared.Whitelist;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Prediction;

/// <summary>
///     Client prediction resets an entity by re-applying the stored server state, then mutates the component again.
///     A networked collection must therefore be copied on apply: if the component shares the state's collection,
///     predicted changes leak into the stored state and survive every rollback.
/// </summary>
public sealed class CMUPredictedCollectionStateTest : GameTest
{
    [Test]
    public async Task FlareCoordinatesDoNotLeakIntoStoredState()
    {
        await AssertRollbackRestores<ActiveFlareSignalComponent>(
            comp => comp.LastCoordinates.Add(NetCoordinates.Invalid),
            comp => comp.LastCoordinates.Count);
    }

    [Test]
    public async Task BarricadeAttacksDoNotLeakIntoStoredState()
    {
        await AssertRollbackRestores<InvulnerabilityTimeComponent>(
            comp => comp.AttacksToExpire.Add(TimeSpan.FromSeconds(1)),
            comp => comp.AttacksToExpire.Count,
            comp => comp.Whitelist = new EntityWhitelist());
    }

    private async Task AssertRollbackRestores<T>(Action<T> predict, Func<T, int> count, Action<T>? init = null)
        where T : Component, new()
    {
        await Client.WaitAssertion(() =>
        {
            var source = CEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            var target = CEntMan.SpawnEntity(null, MapCoordinates.Nullspace);
            try
            {
                var sourceComp = CEntMan.AddComponent<T>(source);
                init?.Invoke(sourceComp);
                predict(sourceComp);
                var get = new ComponentGetState(null, GameTick.Zero);
                CEntMan.EventBus.RaiseComponentEvent(source, sourceComp, ref get);
                Assert.That(get.State, Is.Not.Null);

                var targetComp = CEntMan.AddComponent<T>(target);
                var apply = new ComponentHandleState(get.State, null);
                CEntMan.EventBus.RaiseComponentEvent(target, targetComp, ref apply);
                Assert.That(count(targetComp), Is.EqualTo(1));

                // Predicted tick, then rollback to the same stored server state.
                predict(targetComp);
                predict(targetComp);
                apply = new ComponentHandleState(get.State, null);
                CEntMan.EventBus.RaiseComponentEvent(target, targetComp, ref apply);

                Assert.That(count(targetComp), Is.EqualTo(1), "Rollback must restore the stored server state.");
                Assert.That(count(sourceComp), Is.EqualTo(1), "Predicting one entity must not change another.");
            }
            finally
            {
                CEntMan.DeleteEntity(source);
                CEntMan.DeleteEntity(target);
            }
        });
    }
}
