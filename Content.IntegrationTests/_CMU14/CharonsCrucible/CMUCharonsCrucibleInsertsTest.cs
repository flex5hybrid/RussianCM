using Content.IntegrationTests.Fixtures;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.IntegrationTests._CMU14.CharonsCrucible;

/// <summary>
/// The Charon's Crucible nightmare inserts and sprinkles only load when their scenario or chance rolls, so a planet load
/// test rarely touches them. Load and initialize each one on its own map.
/// </summary>
[TestFixture, NonParallelizable]
public sealed class CMUCharonsCrucibleInsertsTest : GameTest
{
    private static readonly string[] Inserts =
    [
        "lasalle_merc_insert", "lasalle_merc_omicron", "lasalle_merc_hydro", "lasalle_merc_armory",
        "lava_bridge_battle", "silo_field", "armory_alt", "armory_explosives", "armory_fun",
    ];

    [Test]
    [TestCaseSource(nameof(Inserts))]
    public async Task InsertLoadsAndInitializes(string insert)
    {
        var path = new ResPath($"/Maps/CMU14/Planets/CharonsCrucible/Inserts/{insert}.yml");
        await Server.WaitAssertion(() =>
        {
            var maps = Server.System<SharedMapSystem>();
            var loader = Server.System<MapLoaderSystem>();
            var mapUid = maps.CreateMap(out var mapId, runMapInit: false);
            try
            {
                Assert.That(loader.TryLoadGrid(mapId, path, out var grid), Is.True, $"{path} did not load");
                Assert.That(grid, Is.Not.Null);
                maps.InitializeMap(mapId);
                Assert.That(SEntMan.GetComponent<TransformComponent>(grid!.Value).ChildCount, Is.GreaterThan(0),
                    $"{path} loaded without entities");
            }
            finally
            {
                SEntMan.DeleteEntity(mapUid);
            }
        });
    }
}
