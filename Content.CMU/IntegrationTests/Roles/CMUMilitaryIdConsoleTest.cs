using System.Linq;
using Content.Server.CMU14.Ops.ForceOnForce;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Marines.Access;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Roles;

[TestFixture]
public sealed class CMUMilitaryIdConsoleTest : GameTest
{
    private static readonly EntProtoId GovforCoDoor = "CMUAirlockCommandingOfficerGovforLocked";
    private static readonly EntProtoId OpforCoDoor = "CMUAirlockCommandingOfficerOpforLocked";

    [Test]
    public async Task CommandingOfficerAirlockRequiresTheMatchingCommandersId()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var govforDoor = SEntMan.SpawnAttachedTo(GovforCoDoor, map.GridCoords);
            var govforCo = SpawnCard("AU14IDCardGOVFORPlatCo");
            var opforCo = SpawnCard("AU14IDCardOPFORPlatCo");
            var govforAdjutant = SpawnCard("AU14IDCardGOVFORAdjutant");
            var opforAdjutant = SpawnCard("AU14IDCardOPFORAdjutant");

            CheckAccess(govforDoor, govforCo, opforCo, govforAdjutant, opforAdjutant);

            Server.System<FactionSwapSystem>().ConvertGovforGridToOpfor(map.Grid);
            var opforDoor = SEntMan.EntityQueryEnumerator<AccessReaderComponent, MetaDataComponent, TransformComponent>();
            while (opforDoor.MoveNext(out var door, out _, out var meta, out var transform))
            {
                if (transform.GridUid != map.Grid.Owner || meta.EntityPrototype?.ID != OpforCoDoor.Id)
                    continue;

                CheckAccess(door, opforCo, govforCo, opforAdjutant, govforAdjutant);
                return;
            }

            Assert.Fail("Expected the GOVFOR CO airlock to swap to its OPFOR counterpart.");
        });

        AccessComponent SpawnCard(EntProtoId prototype) =>
            SComp<AccessComponent>(SEntMan.SpawnAttachedTo(prototype, map.GridCoords));

        void CheckAccess(EntityUid door, AccessComponent commander, params AccessComponent[] denied)
        {
            var reader = SComp<AccessReaderComponent>(door);
            var accessReader = Server.System<AccessReaderSystem>();
            Assert.That(accessReader.AreAccessTagsAllowed(commander.Tags, reader), Is.True);
            foreach (var card in denied)
                Assert.That(accessReader.AreAccessTagsAllowed(card.Tags, reader), Is.False);
        }
    }

    [TestCase("CMUIDComputerGovfor", "AU14IDCardGOVFORPlatCo", "Govfor", "Opfor", "GOVFOR Access")]
    [TestCase("CMUIDComputerOpfor", "AU14IDCardOPFORPlatCo", "Opfor", "Govfor", "OPFOR Access")]
    public async Task ConsoleUsesItsConfiguredAccessCatalog(
        string terminalPrototype, string authorizationCard, string side, string otherSide, string accessGroup)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var terminal = SEntMan.SpawnEntity(terminalPrototype, map.GridCoords);
            var console = SComp<IdModificationConsoleComponent>(terminal);
            Assert.That(console.AccessList, Has.Count.EqualTo(13));
            Assert.That(console.AccessGroups.Select(id => id.Id), Does.Contain($"CMUIdAccessCategory{side}"));
            Assert.That(console.JobGroups.Select(id => id.Id), Does.Contain($"CMUIdJobCategory{side}"));

            var user = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            var auth = SEntMan.SpawnEntity(authorizationCard, map.GridCoords);
            var target = SEntMan.SpawnEntity("CMUReplacementColonyID", map.GridCoords);
            var hands = Server.System<SharedHandsSystem>();

            void Send<T>(T message) where T : BoundUserInterfaceMessage
            {
                message.Actor = user;
                message.UiKey = IdModificationConsoleUIKey.Key;
                SEntMan.EventBus.RaiseLocalEvent(terminal, message);
            }

            Assert.That(hands.TryPickup(user, auth), Is.True);
            Send(new IdModificationConsoleSignInBuiMsg());
            Assert.That(console.Authenticated, Is.True);

            Assert.That(hands.TryPickup(user, target), Is.True);
            Send(new IdModificationConsoleSignInTargetBuiMsg());
            var tags = SComp<AccessComponent>(target).Tags;
            var original = tags.ToArray();
            var medical = new ProtoId<AccessLevelPrototype>($"AU14Access{side}Medical");
            var foreignMedical = new ProtoId<AccessLevelPrototype>($"AU14Access{otherSide}Medical");

            Send(new IdModificationConsoleAccessChangeBuiMsg(medical, true));
            Assert.That(tags, Does.Contain(medical));
            Send(new IdModificationConsoleAccessChangeBuiMsg(foreignMedical, true));
            Assert.That(tags, Does.Not.Contain(foreignMedical));
            Send(new IdModificationConsoleAccessChangeBuiMsg(medical, false));
            Assert.That(tags, Is.EquivalentTo(original));

            Send(new IdModificationConsoleMultipleAccessChangeBuiMsg("GrantAll", accessGroup));
            Assert.That(tags, Is.EquivalentTo(original.Union(console.AccessList)));
            Send(new IdModificationConsoleMultipleAccessChangeBuiMsg("RevokeAllGroup", string.Empty));
            Assert.That(tags, Is.EquivalentTo(original));
        });
    }
}
