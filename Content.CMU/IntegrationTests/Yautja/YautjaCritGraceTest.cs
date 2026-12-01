using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Xenonids.CriticalGrace;
using Content.Shared.ActionBlocker;
using Content.Shared.Actions;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Yautja;

[TestFixture]
public sealed class YautjaCritGraceTest : GameTest
{
    // cmss13 preds drop the tick they cross crit like a marine, no xeno-style grace
    [TestCase("CMUMobYautja")]
    public async Task YautjaDropStraightIntoCrit(string proto)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var mob = SSpawnAtPosition(proto, map.GridCoords);
            Assert.That(SEntMan.HasComponent<CriticalGraceTimeComponent>(mob), Is.False);
            DamageTo(mob, CritThreshold(mob) + 5);
            Assert.That(Server.System<MobStateSystem>().IsCritical(mob), Is.True);
        });
    }

    [Test]
    public async Task HunterCanLaughDuringArmedCountdownInCrit()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var original = session.AttachedEntity;
        var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
        var laugh = Server.ResolveDependency<ILocalizationManager>().GetString("cmu-yautja-emote-msg-laugh");
        var laughs = 0;
        void OnMessage(ChatMessage message)
        {
            if (message.Channel == ChatChannel.Emotes && message.Message == laugh)
                laughs++;
        }

        NetEntity panelAction = default;
        NetEntity bracerNet = default;
        await Client.WaitPost(() => controller.MessageAdded += OnMessage);
        try
        {
            await Server.WaitAssertion(() =>
            {
                var hunter = SSpawnAtPosition("CMUMobYautja", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, hunter);
                Assert.That(Server.System<YautjaPowerSystem>().TryGetWornBracer(hunter, out var bracer), Is.True);
                Assert.That(Server.System<YautjaSelfDestructSystem>().TryArmSelfDestruct(bracer, hunter, TimeSpan.FromMinutes(1)), Is.True);
                bracerNet = SEntMan.GetNetEntity(bracer);
                panelAction = SEntMan.GetNetEntity(SComp<YautjaComponent>(hunter).AudioPanelAction!.Value);
                DamageTo(hunter, CritThreshold(hunter) + 5);
                Assert.That(Server.System<MobStateSystem>().IsCritical(hunter), Is.True);
                Assert.That(Server.System<ActionBlockerSystem>().CanInteract(hunter, bracer), Is.False);
            });
            await Pair.RunUntilSynced();

            await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new PlayEmoteMessage("CMUYautjaLaugh")));
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() => Assert.That(laughs, Is.EqualTo(1), "laugh from the emote menu"));

            await Client.WaitPost(() => CEntMan.RaisePredictiveEvent(new RequestPerformActionEvent(panelAction, CGameTiming.CurTick)));
            await Pair.RunTicksSync(5);
            await Pair.RunUntilSynced();
            await Client.WaitAssertion(() =>
            {
                var ui = CEntMan.System<SharedUserInterfaceSystem>();
                var bracer = CEntMan.GetEntity(bracerNet);
                Assert.That(ui.IsUiOpen(bracer, YautjaAudioPanelUIKey.Key), Is.True);
                ui.ClientSendUiMessage(bracer, YautjaAudioPanelUIKey.Key, new YautjaAudioPanelEmoteMsg("laugh1"));
            });
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() => Assert.That(laughs, Is.EqualTo(2), "laugh from the bracer audio panel"));
        }
        finally
        {
            await Client.WaitPost(() => controller.MessageAdded -= OnMessage);
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, original));
        }
    }

    [Test]
    public async Task EmoteExceptionRequiresACriticalYautja()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var blocker = Server.System<ActionBlockerSystem>();
            var state = Server.System<MobStateSystem>();
            var marine = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            state.ChangeMobState(marine, MobState.Critical);
            Assert.That(blocker.CanEmote(marine), Is.False);

            var hunter = SSpawnAtPosition("CMUMobYautja", map.GridCoords);
            state.ChangeMobState(hunter, MobState.Dead);
            Assert.That(blocker.CanEmote(hunter), Is.False);
        });
    }

    private float CritThreshold(EntityUid mob)
    {
        Assert.That(Server.System<MobThresholdSystem>().TryGetThresholdForState(mob, MobState.Critical, out var crit), Is.True);
        return crit!.Value.Float();
    }

    // sets total damage to an exact amount so the warning sees both rising and healing changes
    private void DamageTo(EntityUid mob, float total)
    {
        var damageable = Server.System<DamageableSystem>();
        var current = damageable.GetTotalDamage(mob).Float();
        var damage = new DamageSpecifier();
        damage.DamageDict["Blunt"] = total - current;
        damageable.TryChangeDamage(mob, damage, ignoreResistances: true);
    }
}
