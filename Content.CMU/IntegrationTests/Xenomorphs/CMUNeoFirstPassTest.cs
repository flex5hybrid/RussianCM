using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.NightVision;
using Content.Shared._RMC14.Xenonids.Pheromones;
using Content.Shared._RMC14.Xenonids.Construction;
using Content.Shared._RMC14.Xenonids.Guardian.GuardianLink;
using Content.Shared._RMC14.Xenonids.Hive;
using Content.Shared._RMC14.Xenonids.Weeds;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Root;
using Content.Shared.CMU14.Xenomorphs.Pathogen.MycotoxinInject;
using Content.Shared.CMU14.Xenomorphs.Pathogen.Walker;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUNeoFirstPassTest : GameTest
{
    [Test]
    public async Task ReserveProtectsAnAllyAndBreaksWhenRootFalls()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var root = SEntMan.SpawnEntity("CMU14XenoRoot", map.GridCoords);
            var ally = SEntMan.SpawnEntity("CMU14XenoSprinter", map.GridCoords);
            var hive = SEntMan.SpawnEntity("CMUPathogenHive", map.GridCoords);
            var hives = Server.System<SharedXenoHiveSystem>();
            hives.SetHive(root, hive);
            hives.SetHive(ally, hive);
            var reserve = SComp<CMURootReserveComponent>(root);
            var link = new XenoGuardianLinkActionEvent { Target = ally };
            SEntMan.EventBus.RaiseLocalEvent(root, link);
            Assert.That(link.Handled, Is.True);
            Assert.That(SEntMan.HasComponent<CMURootProtectionComponent>(root), Is.True);
            Assert.That(SComp<CMURootProtectionComponent>(ally).Source, Is.EqualTo(root));

            var damage = Server.System<DamageableSystem>();
            var hit = new DamageSpecifier { DamageDict = { ["Blunt"] = 20 } };
            var direct = damage.TryChangeDamage(root, hit, ignoreResistances: true);
            Assert.That(direct!.GetTotal(), Is.EqualTo((FixedPoint2) 20));
            Assert.That(reserve.Remaining, Is.EqualTo((FixedPoint2) 600));
            var linked = damage.TryChangeDamage(ally, hit, ignoreResistances: true);
            Assert.That(linked!.GetTotal(), Is.EqualTo((FixedPoint2) 10));
            Assert.That(reserve.Remaining, Is.EqualTo((FixedPoint2) 590));

            Server.System<MobStateSystem>().ChangeMobState(root, MobState.Critical);
            Assert.That(SEntMan.HasComponent<CMURootProtectionComponent>(ally), Is.False);
            Assert.That(damage.TryChangeDamage(ally, hit, ignoreResistances: true)!.GetTotal(),
                Is.EqualTo((FixedPoint2) 20));
        });
    }

    [Test]
    public async Task MatriarchCanRaiseAnOrdinaryCorpseButCannotReuseABurstHost()
    {
        var map = await Pair.CreateTestMap();
        EntityUid eligible = default;
        EntityUid spent = default;
        await Server.WaitAssertion(() =>
        {
            var matriarch = SEntMan.SpawnEntity("CMU14XenoMatriarch", map.GridCoords);
            eligible = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            spent = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            bool Inject(EntityUid target)
            {
                var action = new CMUXenoMycotoxinInjectActionEvent { Target = target };
                SEntMan.EventBus.RaiseLocalEvent(matriarch, action);
                return action.Handled;
            }

            Assert.That(Inject(eligible), Is.False);
            var mob = Server.System<MobStateSystem>();
            mob.ChangeMobState(spent, MobState.Dead);
            SEntMan.EnsureComponent<CMUBloodburstedHostComponent>(spent);
            Assert.That(Inject(spent), Is.False);
            mob.ChangeMobState(eligible, MobState.Dead);
            Assert.That(Inject(eligible), Is.True);
        });
        await Pair.RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<CMUPathogenWalkerComponent>(spent), Is.False);
            var item = SComp<CMUPathogenWalkerComponent>(eligible).MarkerItem!.Value;
            var bloom = SComp<NightVisionItemComponent>(item);
            var light = SComp<Robust.Server.GameObjects.PointLightComponent>(item);
            Assert.That(bloom.User, Is.EqualTo(eligible));
            Assert.That(light.Enabled, Is.True);
            Server.System<SharedNightVisionSystem>().DisableNightVisionItem((item, bloom), eligible);
            Assert.That(light.Enabled, Is.False);
        });
    }

    [Test]
    public async Task RecoveryPheromonesDoNotOuthealOffWeedPopperDecay()
    {
        var map = await Pair.CreateTestMap();
        EntityUid popper = default;
        await Server.WaitAssertion(() =>
        {
            var hive = SEntMan.SpawnEntity("CMUPathogenHive", map.GridCoords);
            var healer = SEntMan.SpawnEntity("CMU14XenoHazeHealer", map.GridCoords);
            popper = SEntMan.SpawnEntity("CMU14XenoPopper", map.GridCoords);
            var hives = Server.System<SharedXenoHiveSystem>();
            hives.SetHive(healer, hive);
            hives.SetHive(popper, hive);
            var emitter = SEntMan.EnsureComponent<XenoPheromonesObjectComponent>(healer);
            Server.System<SharedXenoPheromonesSystem>().TryActivatePheromonesObject((healer, emitter));
            Server.System<DamageableSystem>().TryChangeDamage(popper, new DamageSpecifier { DamageDict = { ["Blunt"] = 10 } }, true);
        });
        await Pair.RunSeconds(10);
        await Server.WaitAssertion(() =>
        {
            var strength = SComp<XenoRecoveryPheromonesComponent>(popper).Multiplier;
            Assert.That(strength.Float(), Is.GreaterThan(0));
            var damage = Server.System<DamageableSystem>().GetTotalDamage(popper);
            Assert.That(damage.Float(), Is.GreaterThan(10));
        });
    }

    [Test]
    public async Task SeveredWeedsNeedAnotherLivingFriendlyNode()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var hive = SEntMan.SpawnEntity("CMUPathogenHive", map.GridCoords);
            var other = SEntMan.SpawnEntity("CMUPathogenHive", map.GridCoords);
            var system = Server.System<SharedXenoConstructionSystem>();
            var hives = Server.System<SharedXenoHiveSystem>();
            var maps = Server.System<SharedMapSystem>();
            EntityUid Weed(string id, int x)
            {
                var indices = new Vector2i(x, 0);
                maps.SetTile(map.Grid, map.Grid.Comp, indices, map.Tile.Tile);
                var tile = SEntMan.SpawnEntity(id, maps.GridTileToLocal(map.Grid, map.Grid.Comp, indices));
                hives.SetHive(tile, hive);
                return tile;
            }

            var node = Weed("CMU14XenoMyceliumWeedsSource", 0);
            var bridge = Weed("CMU14XenoMyceliumWeeds", 1);
            var edge = Weed("CMU14XenoMyceliumWeeds", 2);
            var weeds = Server.System<SharedXenoWeedsSystem>();
            weeds.AssignSource(bridge, node);
            weeds.AssignSource(edge, node);
            EntityUid? Find() => system.FindPathogenWeedSource(node, (edge, SComp<XenoWeedsComponent>(edge)));
            Assert.That(Find(), Is.EqualTo(node));
            SEntMan.DeleteEntity(bridge);
            Assert.That(Find(), Is.Null);
            var forward = Weed("CMU14XenoMyceliumWeedsSource", 3);
            hives.SetHive(forward, other);
            Assert.That(Find(), Is.Null);
            hives.SetHive(forward, hive);
            Assert.That(Find(), Is.EqualTo(forward));
        });
    }
}
