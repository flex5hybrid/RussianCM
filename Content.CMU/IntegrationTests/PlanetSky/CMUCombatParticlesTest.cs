using Content.Client.CMU14.PlanetSky;
using Content.Client.Explosion;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Fixtures.Attributes;
using Content.Shared.CCVar;
using Content.Shared.Explosion.Components;
using Content.Server.Explosion.EntitySystems;
using Content.Shared.Projectiles;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;
using Robust.Shared.Timing;
using static Content.Client.CMU14.PlanetSky.CMUCombatParticles;

namespace Content.IntegrationTests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUCombatParticlesTest : GameTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task MortarLightExpiresWhileExplosionVisualsAreStillPresent(bool disableFlash)
    {
        await OverrideCVar(Side.Client, CCVars.DisableFlashEffect, disableFlash);
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        var center = new MapCoordinates(12, 0, map.MapId);
        EntityUid flash = default;
        EntityUid visual = default;
        try
        {
            await Server.WaitAssertion(() =>
            {
                var listener = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, listener);
            });
            await Pair.RunUntilSynced();
            await Server.WaitAssertion(() =>
                Server.System<ExplosionSystem>().QueueExplosion(center, "RMCMortar", 1000f, 2f, 30.1f, null));
            await Pair.RunUntilSynced();
            await Pair.RunTicksSync(3);
            await Client.WaitAssertion(() =>
            {
                var query = CEntMan.AllEntityQueryEnumerator<ExplosionVisualsComponent, ExplosionVisualsTexturesComponent>();
                while (query.MoveNext(out var uid, out var explosion, out var textures))
                {
                    if (explosion.Epicenter != center)
                        continue;

                    visual = uid;
                    flash = textures.LightEntity;
                    break;
                }

                Assert.That(CEntMan.EntityExists(visual), Is.True, "Missing mortar visuals");
                Assert.That(CEntMan.EntityExists(flash), Is.EqualTo(!disableFlash), "Initial light should respect flash settings");
            });

            await Pair.RunSeconds(0.55f);
            await Client.WaitAssertion(() =>
            {
                Assert.That(CEntMan.EntityExists(visual), Is.True, "Test requires the server effect to outlive the flash");
                Assert.That(CEntMan.EntityExists(flash), Is.False, "Mortar flash still lights the map");
            });
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, previous));
        }
    }

    [Test]
    public async Task WallImpactAndBlastReachTheClient()
    {
        await Client.WaitAssertion(() =>
        {
            var prototypes = Client.ResolveDependency<IPrototypeManager>();
            using var cover = prototypes.Index<ShaderPrototype>("CMUShelter").InstanceUnique();
            using var rain = prototypes.Index<ShaderPrototype>("CMUPrecipitation").InstanceUnique();
            using var dust = prototypes.Index<ShaderPrototype>("CMUCombatDust").InstanceUnique();
            using var heat = prototypes.Index<ShaderPrototype>("CMUCombatHeat").InstanceUnique();
        });

        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var previous = session.AttachedEntity;
        try
        {
            await Server.WaitAssertion(() =>
            {
                var listener = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
                Server.PlayerMan.SetAttachedEntity(session, listener);
            });
            await Pair.RunUntilSynced();
            await Server.WaitAssertion(() =>
            {
                var wall = SEntMan.SpawnEntity("CMWallMetal", map.GridCoords);
                var round = SEntMan.SpawnEntity("RMCBulletSentry", map.GridCoords);
                Server.System<SharedProjectileSystem>().ProjectileCollide(
                    (round, SEntMan.GetComponent<ProjectileComponent>(round), SEntMan.GetComponent<PhysicsComponent>(round)), wall);
            });
            await Check(Shape.Streak);
            await Server.WaitAssertion(() =>
                Server.System<ExplosionSystem>().QueueExplosion(new MapCoordinates(3, 0, map.MapId), "RMC", 15f, 5f, 4f, null));
            await Check(Shape.Blast);
        }
        finally
        {
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, previous));
        }

        async Task Check(Shape expected)
        {
            await Pair.RunUntilSynced();
            await Pair.RunTicksSync(4);
            await Client.WaitAssertion(() =>
            {
                var particles = Client.System<CMUCombatParticleSystem>().Particles;
                var now = Client.ResolveDependency<IGameTiming>().CurTime.TotalSeconds;
                for (var i = 0; i < Capacity; i++)
                    if (particles.TrySample(i, now, map.MapId, out var sample) && sample.Type == expected)
                        return;

                Assert.Fail($"Missing client particle {expected} on map {map.MapId}");
            });
        }
    }
}
