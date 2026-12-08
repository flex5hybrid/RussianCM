using System.Collections;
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
            nameof(ActiveFlareSignalComponent.LastCoordinates), NetCoordinates.Invalid);
    }

    [Test]
    public async Task BarricadeAttacksDoNotLeakIntoStoredState()
    {
        await AssertRollbackRestores<InvulnerabilityTimeComponent>(
            nameof(InvulnerabilityTimeComponent.AttacksToExpire), TimeSpan.FromSeconds(1),
            comp => comp.Whitelist = new EntityWhitelist());
    }

    // Reached by reflection: component access rules forbid other types from mutating these fields directly.
    private static ICollection Collection(object comp, string field)
    {
        return (ICollection) comp.GetType().GetField(field)!.GetValue(comp)!;
    }

    // The owning systems append (Add on a List; Enqueue on the former Queue).
    private static void Predict(object comp, string field, object item)
    {
        var collection = Collection(comp, field);
        var type = collection.GetType();
        (type.GetMethod("Add") ?? type.GetMethod("Enqueue"))!.Invoke(collection, new[] { item });
    }

    private async Task AssertRollbackRestores<T>(string field, object item, Action<T>? init = null)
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
                Predict(sourceComp, field, item);
                var get = new ComponentGetState(null, GameTick.Zero);
                CEntMan.EventBus.RaiseComponentEvent(source, sourceComp, ref get);
                Assert.That(get.State, Is.Not.Null);

                var targetComp = CEntMan.AddComponent<T>(target);
                var apply = new ComponentHandleState(get.State, null);
                CEntMan.EventBus.RaiseComponentEvent(target, targetComp, ref apply);
                Assert.That(Collection(targetComp, field), Has.Count.EqualTo(1));

                // Predicted tick, then rollback to the same stored server state.
                Predict(targetComp, field, item);
                Predict(targetComp, field, item);
                apply = new ComponentHandleState(get.State, null);
                CEntMan.EventBus.RaiseComponentEvent(target, targetComp, ref apply);

                Assert.That(Collection(targetComp, field), Has.Count.EqualTo(1),
                    "Rollback must restore the stored server state.");
                Assert.That(Collection(sourceComp, field), Has.Count.EqualTo(1),
                    "Predicting one entity must not change another.");
            }
            finally
            {
                CEntMan.DeleteEntity(source);
                CEntMan.DeleteEntity(target);
            }
        });
    }
}
