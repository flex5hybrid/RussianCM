using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Hearing;
using Content.Shared.DoAfter;
using Content.Shared.Medical;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.Medical;

public sealed class FieldTreatmentTest : GameTest
{
    [Test]
    public async Task WalkingSlowsSelfTreatmentAndFiringCancelsIt()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SSpawnAtPosition("MobHuman", map.GridCoords);
            try
            {
                var input = SEntMan.GetComponent<InputMoverComponent>(user);
                var doAfters = SEntMan.System<SharedDoAfterSystem>();
                input.HeldMoveButtons = MoveButtons.Up;
                Assert.That(doAfters.TryStartDoAfter(CreateTreatment(user, user)), Is.False);

                input.HeldMoveButtons = MoveButtons.Up | MoveButtons.Walk;
                var treatment = CreateTreatment(user, user);
                Assert.That(doAfters.TryStartDoAfter(treatment, out var id), Is.True);
                Assert.That(treatment.Delay, Is.EqualTo(TimeSpan.FromSeconds(3)));
                Assert.That(doAfters.GetStatus(id), Is.EqualTo(DoAfterStatus.Running));

                var gunfire = new CMUGunFiredEvent(user, user, map.GridCoords, map.GridCoords);
                SEntMan.EventBus.RaiseEvent(EventSource.Local, ref gunfire);
                Assert.That(doAfters.GetStatus(id), Is.EqualTo(DoAfterStatus.Cancelled));
            }
            finally
            {
                SEntMan.DeleteEntity(user);
            }
        });
    }

    [Test]
    public async Task TreatingSomeoneElseRequiresStandingStill()
    {
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.Spawn("MobHuman");
            var patient = SEntMan.Spawn("MobHuman");

            try
            {
                var input = SEntMan.GetComponent<InputMoverComponent>(user);
                input.HeldMoveButtons = MoveButtons.Up | MoveButtons.Walk;
                Assert.That(SEntMan.System<SharedDoAfterSystem>().TryStartDoAfter(CreateTreatment(user, patient)), Is.False);
            }
            finally
            {
                SEntMan.DeleteEntity(patient);
                SEntMan.DeleteEntity(user);
            }
        });
    }

    private DoAfterArgs CreateTreatment(EntityUid user, EntityUid target) =>
        new(SEntMan, user, TimeSpan.FromSeconds(2), new HealingDoAfterEvent(), user, target)
        {
            RuMCFieldMinimumDelay = 0.35f,
            DistanceThreshold = null,
        };
}
