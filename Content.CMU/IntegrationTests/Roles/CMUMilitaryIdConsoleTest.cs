using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Marines.Access;
using Content.Shared.Access;
using Content.Shared.Access.Components;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Roles;

[TestFixture]
public sealed class CMUMilitaryIdConsoleTest : GameTest
{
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
