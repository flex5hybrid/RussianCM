using System.Collections.Generic;
using System.Linq;
using Content.Client.CMU14.Casino;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.CMU14.Insurgency;
using Content.Server.Power.Components;
using Content.Shared._RMC14.Power;
using Content.Shared.CMU14.Casino;
using Content.Shared.CMU14.Insurgency;
using Content.Shared.CMU14.Roles;
using Content.Shared.CMU14.Threats.Mobs.CLF;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Whitelist;
using Content.Shared.Verbs;
using Robust.Shared.Localization;
using Robust.Shared.Audio.Components;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Casino;

public sealed class CMUSlotMachineTest : InteractionTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlyColonyAndNeroidMobsCanAcquireAndClaimMachines(bool neroid)
    {
        var pack = ToServer(await Spawn("CMUSlotMachinePrivateFlatpack", TargetCoords));
        var tool = ToServer(await Spawn("CMMultitool", PlayerCoords));
        var machine = ToServer(await Spawn("CMUSlotMachinePrivate", PlayerCoords));
        var claim = new CMUSlotMachineClaimMessage { Actor = SPlayer, UiKey = CMUSlotMachineUiKey.Key };
        await Spawn("CMSheetMetal", PlayerCoords);
        await Spawn("CMSheetGlass", PlayerCoords);
        await Spawn("RMCCableCoil", PlayerCoords);
        await CraftItem("CMUSlotMachineFlatpack", shouldSucceed: false);
        await Server.WaitAssertion(() =>
        {
            var whitelist = Server.System<EntityWhitelistSystem>();
            var table = SProtoMan.Index<ConstructionPrototype>("RMCTableGambling");
            var coords = SEntMan.GetCoordinates(TargetCoords);
            void Unpack() => SEntMan.EventBus.RaiseLocalEvent(pack, new InteractUsingEvent(SPlayer, tool, pack, coords));

            Assert.That(whitelist.IsWhitelistFail(table.EntityWhitelist, SPlayer), Is.True);
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(SPlayer, pack), Is.False);
            SEntMan.EventBus.RaiseLocalEvent(machine, (object) claim);
            Assert.That(SEntMan.GetComponent<CMUSlotMachineComponent>(machine).Owner, Is.Null);
            Unpack();
            Assert.That(SEntMan.IsQueuedForDeletion(pack), Is.False);

            if (neroid)
            {
                var faction = SProtoMan.Index<CMUInsurgencyFactionPrototype>("CMUInsforNeroidRegionMob");
                Server.System<InsurgencyFactionApplySystem>().ApplyFaction(faction.Definition);
                SEntMan.EnsureComponent<CLFMemberComponent>(SPlayer);
                Assert.That(SEntMan.HasComponent<CMUInsurgentCasinoMemberComponent>(SPlayer), Is.True);
            }
            else
            {
                SEntMan.EnsureComponent<CMUMobMemberComponent>(SPlayer);
            }

            Assert.That(whitelist.IsWhitelistFail(table.EntityWhitelist, SPlayer), Is.False);
            Unpack();
            Assert.That(SEntMan.IsQueuedForDeletion(pack), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(machine, (object) claim);
            Assert.That(SEntMan.GetComponent<CMUSlotMachineComponent>(machine).Owner, Is.EqualTo(SPlayer));
        });
        await CraftItem("CMUSlotMachineFlatpack");
        await Server.WaitAssertion(() =>
        {
            Assert.That(Server.System<SharedHandsSystem>().EnumerateHeld(SPlayer)
                .Any(item => SEntMan.GetComponent<MetaDataComponent>(item).EntityPrototype?.ID == "CMUSlotMachinePrivateFlatpack"), Is.True);
        });
    }

    [Test]
    public async Task DirectSpinSettlesForThePlayerAtTheConfiguredRate()
    {
        var uid = ToServer(await Spawn("CMUSlotMachinePrivate", TargetCoords));
        var other = ToServer(await Spawn("CMUSlotMachinePrivate", PlayerCoords));
        await Server.WaitAssertion(() =>
        {
            var machine = SEntMan.GetComponent<CMUSlotMachineComponent>(uid);
            void Configure(int divisor, int percent) => SEntMan.EventBus.RaiseLocalEvent(uid,
                (object) new CMUSlotMachineSetPayoutMessage(divisor, percent) { Actor = SPlayer, UiKey = CMUSlotMachineUiKey.Key });
            Configure(20, 50);
            Assert.That(machine.ScoreDivisor, Is.EqualTo(10));
            SEntMan.EnsureComponent<CMUMobMemberComponent>(SPlayer);
            Configure(20, 50);
            Configure(0, 101);
            Assert.That(machine.ScoreDivisor, Is.EqualTo(20));
            Assert.That(machine.JackpotPercent, Is.EqualTo(50));

            SEntMan.RemoveComponent<CMUMobMemberComponent>(SPlayer);
            // Supply power on the test grid and force a jackpot with only sevens on the strip.
            SEntMan.RemoveComponent<RMCPowerReceiverComponent>(uid);
            SEntMan.GetComponent<ApcPowerReceiverComponent>(uid).NeedsPower = false;
            foreach (var symbol in machine.Symbols)
                symbol.Weight = 0;
            machine.Symbols[machine.JackpotSymbol].Weight = 1;
            machine.Jackpot = 100;
            machine.Balance = machine.SpinPrice;
            var pull = new ActivateInWorldEvent(SPlayer, uid, true);
            SEntMan.EventBus.RaiseLocalEvent(uid, pull);
            Assert.That(pull.Handled, Is.True);
            Assert.That(Server.System<SharedUserInterfaceSystem>().IsUiOpen(uid, CMUSlotMachineUiKey.Key, SPlayer), Is.False);
            Assert.That(machine.Spinning, Is.True);
            SEntMan.EventBus.RaiseLocalEvent(uid, new ActivateInWorldEvent(SPlayer, uid, true));
            Assert.That(machine.Players.Values.Single().Spins, Is.EqualTo(1));

            int SoundCount(string file) => SEntMan.EntityQuery<AudioComponent>()
                .Count(audio => audio.FileName == "/Audio/CMU14/Casino/SlotMachine/" + file);
            Assert.That(SoundCount("armpull.ogg"), Is.EqualTo(1));
            Assert.That(SoundCount("rolling.ogg"), Is.EqualTo(1));
            Assert.That(SoundCount("jackpot.ogg"), Is.Zero);

            var now = Server.ResolveDependency<IGameTiming>().CurTime;
            var system = Server.System<Content.Server.CMU14.Casino.CMUSlotMachineSystem>();
            machine.SpinEnd = now + TimeSpan.FromSeconds(0.51);
            system.Update(0);
            Assert.That(SoundCount("jackpot.ogg"), Is.Zero);
            machine.SpinEnd = now + TimeSpan.FromSeconds(0.49);
            system.Update(0);
            system.Update(0);
            Assert.That(SoundCount("jackpot.ogg"), Is.EqualTo(1));
            Assert.That(machine.RollingSound, Is.Null);
            machine.SpinEnd = now;
        });

        var expectedEntry = string.Empty;
        await RunTicks(2);
        await Server.WaitAssertion(() =>
        {
            var machine = SEntMan.GetComponent<CMUSlotMachineComponent>(uid);
            var player = machine.Players.Values.Single();
            var result = CMUSlotMachineScoring.Evaluate(machine.Grid, machine);
            Assert.That(result.Jackpot, Is.True);
            var payout = result.Payout + (100 + machine.SpinPrice) / 2;
            Assert.That(machine.Balance, Is.EqualTo(payout));
            Assert.That(player.Wagered, Is.EqualTo(machine.SpinPrice));
            Assert.That(player.Paid, Is.EqualTo(payout));
            Assert.That(player.Jackpots, Is.EqualTo(1));
            Assert.That(SEntMan.GetComponent<CMUSlotMachineComponent>(other).Players, Is.Empty);

            expectedEntry = Loc.GetString("cmu-slot-machine-ledger-player", ("name", player.Name), ("spins", 1),
                ("jackpots", 1), ("wagered", machine.SpinPrice), ("paid", payout), ("net", payout - machine.SpinPrice));

            var verbs = Server.System<SharedVerbSystem>();
            var cashOut = verbs.GetLocalVerbs(uid, SPlayer, typeof(Verb))
                .Single(v => v.Text == Loc.GetString("cmu-slot-machine-cash-out"));
            verbs.ExecuteVerb(cashOut, SPlayer, uid);
            Assert.That(machine.Balance, Is.Zero);
            Assert.That(player.Paid, Is.EqualTo(payout));

            SEntMan.EnsureComponent<CMUMobMemberComponent>(SPlayer);
            var manage = verbs.GetLocalVerbs(uid, SPlayer, typeof(Verb))
                .Single(v => v.Text == Loc.GetString("cmu-slot-machine-owner-controls"));
            verbs.ExecuteVerb(manage, SPlayer, uid);
        });

        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var windows = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.Children;
            var panel = windows.OfType<CMUSlotMachineOwnerWindow>().Single();
            var rows = Descendants(panel).OfType<RichTextLabel>();
            Assert.That(rows.Any(row => row.GetMessage() == expectedEntry), Is.True,
                "Opening management must deliver the player's private ledger to the mob client.");
        });
    }

    private static IEnumerable<Control> Descendants(Control control)
    {
        foreach (var child in control.Children)
        {
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }
}
