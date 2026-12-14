using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._RMC14.Attachable.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Attachable;

[TestFixture]
public sealed class CMUBipodReplacementTest : InteractionTest
{
    [TestCase("RMCWeaponLMGQYJ72", true)] // RuMC edit
    [TestCase("RMCWeaponLMGM60", true)]
    public async Task SwapMountedBipod(string gunPrototype, bool canReplace)
    {
        const string underbarrel = "rmc-aslot-underbarrel";
        var gun = ToServer(await SpawnTarget(gunPrototype));
        var spare = ToServer(await PlaceInHands("RMCAttachmentBipod"));
        EntityUid original = default;
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<AttachableHolderSystem>().TryGetAttachable(gun, underbarrel, out var mounted), Is.True);
            original = mounted.Owner;
        });

        await Interact();

        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<AttachableHolderSystem>().TryGetAttachable(gun, underbarrel, out var mounted), Is.True);
            Assert.That(mounted.Owner, Is.EqualTo(canReplace ? spare : original));
            if (!canReplace)
                Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.EqualTo(spare));
        });
    }
}
