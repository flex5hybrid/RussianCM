using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Roles;

[TestFixture]
public sealed class CMUGlobalPinLoadoutTest : GameTest
{
    [Test]
    public async Task OnlyTheGlobalLoadoutOffersPins()
    {
        await Server.WaitAssertion(() => CheckPins(SProtoMan));
        await Client.WaitAssertion(() => CheckPins(CProtoMan));
    }

    private static void CheckPins(IPrototypeManager prototypes)
    {
        var withPins = prototypes.EnumeratePrototypes<RoleLoadoutPrototype>()
            .Where(role => role.Groups.Contains(HumanoidCharacterProfile.GlobalPinsGroup))
            .Select(role => role.ID);
        Assert.That(withPins, Is.EquivalentTo(new[] { HumanoidCharacterProfile.GlobalLoadoutId }));
    }
}
