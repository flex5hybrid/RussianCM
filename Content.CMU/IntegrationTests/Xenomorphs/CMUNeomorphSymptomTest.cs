using Content.Client.Body;
using Content.IntegrationTests.Fixtures;
using Content.Server.Humanoid;
using Content.Shared._RMC14.Xenonids.Parasite;
using Content.Shared.Damage.Systems;
using Content.Shared.Humanoid;
using Robust.Client.GameObjects;

namespace Content.IntegrationTests.CMU14.Xenomorphs;

[TestFixture]
public sealed class CMUNeomorphSymptomTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task ConfirmedNeomorphProducesRecurringSymptomsAndReversiblePallor()
    {
        var map = await Pair.CreateTestMap();
        var skin = Color.FromHex("#805942");
        var eyes = Color.FromHex("#538051");
        EntityUid patient = default;
        NetEntity patientNet = default;
        VictimInfectedComponent infection = default!;
        TimeSpan nextSymptom = default;
        await Server.WaitAssertion(() =>
        {
            patient = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            Server.System<SharedGodmodeSystem>().EnableGodmode(patient);
            patientNet = SEntMan.GetNetEntity(patient);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, patient);
            Assert.That(Server.System<HumanoidOrganAppearanceSystem>().TrySetColors(patient, skin, eyes), Is.True);
            infection = SEntMan.EnsureComponent<VictimInfectedComponent>(patient);
            // Put a regular infection at stage one with several minutes left before the burst.
            Server.System<SharedXenoParasiteSystem>().SetBurstDelay((patient, infection), infection.BurstDelay * 0.75);
        });
        await Pair.RunUntilSynced();

        Color LayerColor(HumanoidVisualLayers key)
        {
            var body = CEntMan.GetEntity(patientNet);
            Assert.That(Client.System<SpriteSystem>().LayerMapTryGet(body, key, out var index, false), Is.True);
            return CComp<SpriteComponent>(body)[index].Color;
        }

        await Client.WaitAssertion(() => Assert.That(LayerColor(HumanoidVisualLayers.Head), Is.EqualTo(skin)));
        await Server.WaitAssertion(() =>
        {
            Assert.That(infection.CurrentStage, Is.EqualTo(1));
            Assert.That(infection.NextNeomorphSymptom, Is.EqualTo(TimeSpan.Zero));
            Server.System<SharedXenoParasiteSystem>().SetBurstSpawn((patient, infection), "CMU14XenoBloodburster");
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() =>
        {
            var visuals = Client.System<VisualBodySystem>();
            visuals.FrameUpdate(1f);
            var first = LayerColor(HumanoidVisualLayers.Head);
            Assert.That(first.R, Is.GreaterThan(skin.R));
            visuals.FrameUpdate(4f);
            Assert.That(LayerColor(HumanoidVisualLayers.Head).R, Is.GreaterThan(first.R));
            Assert.That(LayerColor(HumanoidVisualLayers.Eyes), Is.EqualTo(eyes));
        });
        await Server.WaitAssertion(() =>
        {
            nextSymptom = infection.NextNeomorphSymptom;
            Assert.That(nextSymptom - SGameTiming.CurTime, Is.InRange(TimeSpan.FromSeconds(55), TimeSpan.FromMinutes(1)));
        });
        await Pair.RunSeconds(2);
        await Server.WaitAssertion(() => Assert.That(infection.NextNeomorphSymptom, Is.EqualTo(nextSymptom)));
        await Pair.RunSeconds(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(infection.NextNeomorphSymptom, Is.GreaterThan(nextSymptom));
            Assert.That(Server.System<SharedXenoParasiteSystem>().TryCureEarlyInfection((patient, infection)), Is.True);
        });
        await Pair.RunUntilSynced();
        await Client.WaitAssertion(() => Assert.That(LayerColor(HumanoidVisualLayers.Head), Is.EqualTo(skin)));
    }
}
