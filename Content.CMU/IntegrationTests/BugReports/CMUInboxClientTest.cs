using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Announce.Core;
using Content.Server._RMC14.Language.Systems;
using Content.Server.Chat.Systems;
using Content.Server.CMU14.Ops.ThirdParty;
using Content.Shared._RMC14.Announce;
using Content.Shared._RMC14.Input;
using Content.Shared._RMC14.Inventory;
using Content.Shared.Chat;
using Content.Shared.CMU14.Round.Antags.Rider;
using Content.Shared.CMU14.Threats;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Client.GameObjects;
using Robust.Client.Input;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using System.Linq;

namespace Content.IntegrationTests.CMU14.BugReports;

[TestFixture]
public sealed class CMUInboxClientTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task CalledCommandosGetTheirRadioAndTheirSidesAnnouncements()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var party = Server.ResolveDependency<IPrototypeManager>().Index<ThirdPartyPrototype>("UPPLineCommandos");
            Assert.That(party.SpeaksColonyLanguage, Is.True);
            Assert.That(party.CallerCommunications, Is.EqualTo(ThirdPartyCallerCommunications.Announcements));
            var filter = new AnnouncementTargetFilter(SEntMan);
            foreach (var role in new[] { "CMUJobUPPLineCommando", "CMUJobUPPLineCommandoLeader", "CMUJobUPPLineCommandoMedic" })
            {
                var member = SEntMan.SpawnEntity(role, map.GridCoords);
                Assert.That(Server.System<InventorySystem>().TryGetSlotEntity(member, "ears", out var radio), Is.True);
                Assert.That(SEntMan.GetComponent<MetaDataComponent>(radio!.Value).EntityPrototype?.ID, Is.EqualTo("RMCHeadsetGROM"));
                Server.System<CMUThirdPartyCallerSystem>().IssueCommunications(member, "opfor", party.CallerCommunications!.Value);
                Server.PlayerMan.SetAttachedEntity(ServerSession!, member);
                Assert.That(filter.Build(AnnouncementTarget.Opfor).Recipients, Does.Contain(ServerSession));
                Assert.That(filter.Build(AnnouncementTarget.Govfor).Recipients, Does.Not.Contain(ServerSession));
            }
        });
    }

    [Test]
    public async Task LocalYautjaSpeechFollowsTheControllingRider()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hunter = default;
        EntityUid rider = default;
        EntityUid host = default;
        await Server.WaitPost(() =>
        {
            hunter = SEntMan.SpawnEntity("CMUMobYautja", map.GridCoords);
            rider = SEntMan.SpawnEntity("CMURiderHatchling", map.GridCoords);
            host = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.System<LanguageSystem>().SetLanguage(hunter, "Yautja");
        });

        var messages = new List<ChatMessage>();
        var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
        await Client.WaitPost(() => controller.MessageAdded += messages.Add);
        try
        {
            foreach (var (body, seized, expected) in new[] { (rider, false, true), (host, false, false), (host, true, true) })
            {
                await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(ServerSession!, body));
                await Pair.RunTicksSync(3);
                await Client.WaitPost(messages.Clear);
                await Server.WaitPost(() =>
                {
                    var controlling = SEntMan.GetComponent<RiderComponent>(rider);
                    SEntMan.EnsureComponent<RiddenComponent>(host).Rider = rider;
                    controlling.SeizeActive = seized;
                    Server.System<ChatSystem>().TrySendInGameICMessage(hunter, "listen to the hunter", InGameICChatType.Speak,
                        hideChat: false, ignoreActionBlocker: true);
                    controlling.SeizeActive = false;
                });
                await Pair.RunTicksSync(3);
                await Client.WaitAssertion(() => Assert.That(messages.Any(message => message.Channel == ChatChannel.Local &&
                    message.Message.Contains("listen to the hunter", StringComparison.OrdinalIgnoreCase)), Is.EqualTo(expected)));
            }
        }
        finally
        {
            await Client.WaitPost(() => controller.MessageAdded -= messages.Add);
        }
    }

    [Test]
    public async Task TwoDroppedGunsReturnToDistinctHandsOneKeypressAtATime()
    {
        var map = await Pair.CreateTestMap();
        EntityUid hunter = default;
        NetEntity hunterNet = default;
        await Server.WaitAssertion(() =>
        {
            hunter = SEntMan.SpawnEntity("CMUMobYautja", map.GridCoords);
            hunterNet = SEntMan.GetNetEntity(hunter);
            Server.PlayerMan.SetAttachedEntity(Server.PlayerMan.Sessions.Single(), hunter);
            var hands = Server.System<SharedHandsSystem>();
            // Both drop and deletion can happen before the owner receives any network state for the item.
            var discarded = SEntMan.SpawnEntity("CMWeaponPistolM1984", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(hunter, discarded), Is.True);
            Assert.That(hands.TryDrop(hunter, discarded), Is.True);
            SEntMan.DeleteEntity(discarded);

            var first = SEntMan.SpawnEntity("CMWeaponPistolM1984", map.GridCoords);
            var second = SEntMan.SpawnEntity("CMWeaponPistolM1984", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(hunter, first), Is.True);
            Assert.That(hands.TryPickupAnyHand(hunter, second), Is.True);
            foreach (var gun in new[] { first, second })
            {
                Assert.That(hands.TryDrop(hunter, gun), Is.True);
                var dropped = new RMCDroppedEvent(hunter);
                SEntMan.EventBus.RaiseLocalEvent(gun, ref dropped);
            }
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var history = CEntMan.GetComponent<RMCPickupDroppedItemsComponent>(CEntMan.GetEntity(hunterNet));
            Assert.That(history.DroppedItems.Distinct().Count(), Is.EqualTo(2));
            Assert.That(history.DroppedItems, Has.Count.EqualTo(2));
        });

        for (var count = 1; count <= 2; count++)
        {
            foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
            {
                await Client.WaitPost(() =>
                {
                    var key = CMKeyFunctions.RMCPickUpDroppedItems;
                    var timing = Client.ResolveDependency<IGameTiming>();
                    var input = Client.ResolveDependency<IInputManager>();
                    var message = new ClientFullInputCmdMessage(timing.CurTick, timing.TickFraction,
                        input.NetworkBindMap.KeyFunctionID(key)) { State = state };
                    Client.System<InputSystem>().HandleInputCommand(Client.PlayerMan.LocalSession!, key, message);
                });
                await Pair.RunTicksSync(5);
            }
            await Pair.RunUntilSynced();
            NetEntity[] held = [];
            await Server.WaitAssertion(() =>
            {
                held = Server.System<SharedHandsSystem>().EnumerateHeld(hunter).Select(uid => SEntMan.GetNetEntity(uid)).ToArray();
                Assert.That(held, Has.Length.EqualTo(count));
            });
            await Client.WaitAssertion(() =>
            {
                var user = CEntMan.GetEntity(hunterNet);
                var clientHeld = Client.System<SharedHandsSystem>().EnumerateHeld(user).Select(uid => CEntMan.GetNetEntity(uid));
                Assert.That(clientHeld, Is.EquivalentTo(held));
                Assert.That(CEntMan.GetComponent<RMCPickupDroppedItemsComponent>(user).DroppedItems, Has.Count.EqualTo(2 - count));
            });
        }
    }
}
