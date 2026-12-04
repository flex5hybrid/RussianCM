using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.CMU14.Insurgency;
using Content.Shared._RMC14.Doors;
using Content.Shared._RMC14.Explosion;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Insurgency;

[TestFixture]
public sealed class CMUInsurgencyDoorRepairTest : InteractionTest
{
    [TestCase("RMCPodDoorAlmayer", true)]
    [TestCase("RMCShutterHybrisaWindow", false)]
    public async Task RepairAndRebuildAtOriginalDoorway(string prototype, bool blast)
    {
        const string buttonId = "test_gate_control";
        await SetTile(Plating, TargetCoords);
        await SpawnTarget(prototype);
        var original = STarget!.Value;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<CMUInsurgencyDoorComponent>(original), Is.False);
            // Use the real rule's configuration without starting its unrelated victory conditions.
            var rule = SEntMan.SpawnEntity(null, SEntMan.GetCoordinates(PlayerCoords));
            var config = (CMUInsurgencyDoorRepairRuleComponent) ProtoMan.Index<EntityPrototype>("InsWinConditionsRule")
                .Components["CMUInsurgencyDoorRepairRule"].Component;
            SEntMan.AddComponent<CMUInsurgencyDoorRepairRuleComponent>(rule).DoorRepairComponents = config.DoorRepairComponents;
            SEntMan.AddComponent<ActiveGameRuleComponent>(rule);
            var start = new GameRuleStartedEvent(rule, "InsWinConditionsRule");
            SEntMan.EventBus.RaiseLocalEvent(rule, ref start);
            Assert.That(SEntMan.HasComponent<CMUInsurgencyDoorComponent>(original), Is.True);

            Server.System<MetaDataSystem>().SetEntityName(original, "East gate");
#pragma warning disable RA0002 // Model a mapper's per-instance button ID.
            SEntMan.GetComponent<RMCPodDoorComponent>(original).Id = buttonId;
#pragma warning restore RA0002
            var damage = Server.System<DamageableSystem>();
            damage.TryChangeDamage(original, new DamageSpecifier { DamageDict = { ["Blunt"] = 10, ["Structural"] = 20 } }, true);
            Assert.That(damage.GetTotalDamage(original).Int(), Is.EqualTo(30));
        });

        var torch = await PlaceInHands("RMCWelderAdmin");
        var fuel = 0f;
        await Server.WaitAssertion(() => fuel = Fuel(torch));
        await Interact();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<DamageableSystem>().GetTotalDamage(original).Int(), Is.Zero);
            Assert.That(Fuel(torch), Is.LessThanOrEqualTo(fuel - 1));
            if (blast)
            {
                var ev = new ExplosionReceivedEvent("RMCOB", Transform.GetMapCoordinates(original),
                    new DamageSpecifier { DamageDict = { ["Structural"] = 50 } });
                SEntMan.EventBus.RaiseLocalEvent(original, ref ev);
            }
            else
            {
                // The same destruction action used after a successful vehicle smash.
                Assert.That(Server.System<SharedDestructibleSystem>().DestroyEntity(original), Is.True);
            }
        });
        await RunTicks(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(original), Is.False);
            var frame = SEntMan.EntityQuery<CMUInsurgencyDoorFrameComponent>().Single();
            Assert.That(frame.DoorPrototype?.Id, Is.EqualTo(prototype));
            Target = SEntMan.GetNetEntity(frame.Owner);
        });
        await Interact();
        await InteractUsing("CMSheetMetal", 20);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<CMUInsurgencyDoorFrameComponent>(STarget!.Value).Plated, Is.False));
        var shortStack = await PlaceInHands("CMSheetPlasteel", 19);
        await Interact();
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<CMUInsurgencyDoorFrameComponent>(STarget!.Value).Plated, Is.False);
            Assert.That(SEntMan.GetComponent<StackComponent>(ToServer(shortStack)).Count, Is.EqualTo(19));
        });
        var sheets = await PlaceInHands("CMSheetPlasteel", 21);
        await Interact();
        await Interact();
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<StackComponent>(ToServer(sheets)).Count, Is.EqualTo(1)));
        torch = await PlaceInHands("RMCWelderAdmin", enableToggleable: false);
        await Interact();
        Assert.That(SEntMan.HasComponent<CMUInsurgencyDoorFrameComponent>(STarget!.Value), Is.True);
        torch = await PlaceInHands("RMCWelderAdmin");
        await Interact(awaitDoAfters: false);
        // A destroyed door must still be open to traffic after an ordinary repair cycle.
        await RunSeconds(5);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.HasComponent<CMUInsurgencyDoorFrameComponent>(STarget!.Value), Is.True));
        await CancelDoAfters();
        await Server.WaitAssertion(() => fuel = Fuel(torch));
        await Interact();

        NetEntity button = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityQuery<CMUInsurgencyDoorFrameComponent>().Any(), Is.False);
            Assert.That(Fuel(torch), Is.LessThanOrEqualTo(fuel - 1));
            var door = SEntMan.EntityQuery<RMCPodDoorComponent>().Single(d => d.Id == buttonId).Owner;
            Target = SEntMan.GetNetEntity(door);
            AssertPrototype(prototype);
            Assert.That(SEntMan.GetComponent<MetaDataComponent>(door).EntityName, Is.EqualTo("East gate"));
            Assert.That(Transform.GetMapCoordinates(door), Is.EqualTo(Transform.ToMapCoordinates(SEntMan.GetCoordinates(TargetCoords))));
            Assert.That(SEntMan.HasComponent<CMUInsurgencyDoorComponent>(door), Is.True);
            var control = SEntMan.SpawnEntity("RMCPodDoorButton", SEntMan.GetCoordinates(PlayerCoords));
            Server.System<MetaDataSystem>().SetEntityName(control, buttonId);
            Server.System<SharedPowerReceiverSystem>().SetNeedsPower(control, false);
            Server.System<SharedPowerReceiverSystem>().SetNeedsPower(door, false);
            button = SEntMan.GetNetEntity(control);
        });
        await Activate(button);
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
            Assert.That(SEntMan.GetComponent<DoorComponent>(STarget!.Value).State, Is.EqualTo(DoorState.Open)));
    }

    private float Fuel(NetEntity torch)
    {
        Assert.That(Server.System<SharedSolutionContainerSystem>().TryGetSolution(ToServer(torch), "welder",
            out _, out var solution), Is.True);
        return solution!.GetTotalPrototypeQuantity("WeldingFuel").Float();
    }
}
