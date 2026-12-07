using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Pulling;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;

namespace Content.IntegrationTests.CMU14.Pulling;

/// <summary>
/// Pulling a mob with both hands free blocks both hands and is faster than a one-handed pull;
/// releasing one hand falls back to a one-handed pull, and stopping leaves no virtual items behind.
/// </summary>
[TestFixture]
public sealed class CMUTwoHandedPullTest : GameTest
{
    private const string Human = "CMMobHuman";
    private const string Tool = "CMCrowbar";

    [Test]
    public async Task OneHandedAndTwoHandedPulls()
    {
        var map = await Pair.CreateTestMap();
        EntityUid oneHanded = default;
        EntityUid twoHanded = default;
        EntityUid targetA = default;
        EntityUid targetB = default;

        await Server.WaitAssertion(() =>
        {
            var pulling = Server.System<PullingSystem>();
            var hands = Server.System<SharedHandsSystem>();

            oneHanded = SEntMan.SpawnAtPosition(Human, map.GridCoords);
            twoHanded = SEntMan.SpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(0, 3)));
            targetA = SEntMan.SpawnAtPosition(Human, map.GridCoords.Offset(Vector2.UnitX));
            targetB = SEntMan.SpawnAtPosition(Human, map.GridCoords.Offset(new Vector2(1, 3)));

            var tool = SEntMan.SpawnAtPosition(Tool, map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(oneHanded, tool), Is.True);

            // One hand busy: the normal one-handed pull.
            Assert.That(pulling.TryStartPull(oneHanded, targetA), Is.True);
            Assert.That(CountGrips(oneHanded, targetA), Is.EqualTo(1));
            Assert.That(SEntMan.GetComponent<CMUTwoHandedPullComponent>(oneHanded).Active, Is.False);

            // Both hands free: two grips and the two-handed state.
            Assert.That(pulling.TryStartPull(twoHanded, targetB), Is.True);
            Assert.That(CountGrips(twoHanded, targetB), Is.EqualTo(2));
            Assert.That(SEntMan.GetComponent<CMUTwoHandedPullComponent>(twoHanded).Active, Is.True);

            var oneSpeed = SEntMan.GetComponent<MovementSpeedModifierComponent>(oneHanded);
            var twoSpeed = SEntMan.GetComponent<MovementSpeedModifierComponent>(twoHanded);
            Assert.That(twoSpeed.CurrentWalkSpeed, Is.GreaterThan(oneSpeed.CurrentWalkSpeed));
            Assert.That(twoSpeed.CurrentSprintSpeed, Is.GreaterThan(oneSpeed.CurrentSprintSpeed));

            // Dropping one grip keeps the pull going one-handed.
            var grip = hands.EnumerateHands(twoHanded)
                .First(hand => hands.TryGetHeldItem(twoHanded, hand, out var held) &&
                               SEntMan.HasComponent<VirtualItemComponent>(held.Value));
            Assert.That(hands.TryDrop(twoHanded, grip), Is.True);
            Assert.That(SEntMan.GetComponent<PullerComponent>(twoHanded).Pulling, Is.EqualTo(targetB));
            Assert.That(SEntMan.GetComponent<CMUTwoHandedPullComponent>(twoHanded).Active, Is.False);
            Assert.That(twoSpeed.CurrentWalkSpeed, Is.EqualTo(oneSpeed.CurrentWalkSpeed).Within(0.001f));
        });

        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            var pulling = Server.System<PullingSystem>();
            Assert.That(CountGrips(twoHanded, targetB), Is.EqualTo(1));

            // Start two-handed again, then stop: no grips may linger.
            Assert.That(pulling.TryStopPull(targetB, SEntMan.GetComponent<PullableComponent>(targetB)), Is.True);
            Assert.That(pulling.TryStartPull(twoHanded, targetB), Is.True);
            Assert.That(SEntMan.GetComponent<CMUTwoHandedPullComponent>(twoHanded).Active, Is.True);
            Assert.That(pulling.TryStopPull(targetB, SEntMan.GetComponent<PullableComponent>(targetB)), Is.True);
            Assert.That(pulling.TryStopPull(targetA, SEntMan.GetComponent<PullableComponent>(targetA)), Is.True);
            Assert.That(SEntMan.GetComponent<CMUTwoHandedPullComponent>(twoHanded).Active, Is.False);
        });

        await RunTicksSync(1);

        await Server.WaitAssertion(() =>
        {
            Assert.That(CountGrips(twoHanded, targetB), Is.EqualTo(0));
            Assert.That(CountGrips(oneHanded, targetA), Is.EqualTo(0));
        });
    }

    private int CountGrips(EntityUid puller, EntityUid target)
    {
        var hands = Server.System<SharedHandsSystem>();
        return hands.EnumerateHeld(puller).Count(held =>
            !SEntMan.IsQueuedForDeletion(held) &&
            SEntMan.TryGetComponent(held, out VirtualItemComponent? virt) &&
            virt.BlockingEntity == target);
    }
}
