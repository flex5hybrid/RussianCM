using Content.IntegrationTests.Fixtures;

namespace Content.IntegrationTests.CMU.Medical;

public sealed class CMUMedibotSpawnerTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false };

    [Test]
    public async Task MedibotSpawnerSpawnsAMedibot()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitPost(() => SSpawnAtPosition("CMUSpawnerMedibot", map.GridCoords));
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            var found = false;
            var query = SEntMan.AllEntityQueryEnumerator<MetaDataComponent>();
            while (query.MoveNext(out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == "CMUMedibot")
                    found = true;
            }

            Assert.That(found, "the medibot spawner should spawn a medibot");
        });
    }
}
