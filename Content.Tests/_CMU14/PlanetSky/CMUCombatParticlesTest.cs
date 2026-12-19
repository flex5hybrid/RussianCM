using System;
using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using Content.Shared.Projectiles;
using NUnit.Framework;
using Robust.Shared.Map;
using static Content.Client.CMU14.PlanetSky.CMUCombatParticles;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUCombatParticlesTest
{
    private static readonly MapCoordinates Point = new(0, 0, new MapId(1));

    [TestCase("CMWallMetal", CMUImpactSurface.Metal)]
    [TestCase("CMWallReinforcedAlmayer", CMUImpactSurface.Metal)]
    [TestCase("RMCWallSandstone", CMUImpactSurface.Stone)]
    [TestCase("RMCBarricadePlasteel", CMUImpactSurface.Metal)]
    [TestCase("CMBarricadeSandbag", CMUImpactSurface.Dust)]
    [TestCase("RMCBarricadeWood", CMUImpactSurface.Wood)]
    [TestCase("RMCWindowReinforced", CMUImpactSurface.Glass)]
    [TestCase("RMCWallInvisibleBulletBlocker", CMUImpactSurface.None)]
    [TestCase("RMCWallResin", CMUImpactSurface.None)]
    public void Surfaces(string id, CMUImpactSurface expected)
        => Assert.That(SharedProjectileSystem.CMUMaterial(id), Is.EqualTo(expected));

    [TestCase(1, 0, 0)]
    [TestCase(0, 1, 64)]
    [TestCase(-1, 0, 128)]
    [TestCase(0, -1, 192)]
    public void Heading(int x, int y, int expected)
        => Assert.That(SharedProjectileSystem.CMUHeading(new Vector2(x, y)), Is.EqualTo(expected));

    [Test]
    public void MuzzleDetachesAndMortarLingers()
    {
        var scene = new CMUCombatParticles();
        scene.Muzzle(Point, Vector2.UnitX, 10, false);
        Assert.That(scene.TrySample(0, 9.9, Point.MapId, out _), Is.False);
        Assert.That(scene.TrySample(0, 10.15, new MapId(2), out _), Is.False);
        Assert.That(scene.TrySample(0, 10.15, Point.MapId, out var first), Is.True);
        Assert.That(first.Center.X, Is.Positive);
        Assert.That(scene.TrySample(0, 10.4, Point.MapId, out var second), Is.True);
        Assert.That(second.Size.X, Is.GreaterThan(first.Size.X));
        Assert.That(Count(scene, Shape.Cloud, 11.4), Is.Zero);
        scene.Muzzle(Point, Vector2.UnitY, 12, true);
        Assert.That(Count(scene, Shape.Cloud, 13.4), Is.Positive);
        Assert.That(Count(scene, Shape.Cloud, 15), Is.Zero);
    }

    [Test]
    public void MetalThrowsSparksBackTowardTheIncomingRound()
    {
        var scene = new CMUCombatParticles();
        scene.Impact(Point, CMUImpactSurface.Metal, 0, 0);
        Assert.That(Count(scene, Shape.Streak, .08), Is.EqualTo(8));
        for (var i = 0; i < Capacity; i++)
            if (scene.TrySample(i, .08, Point.MapId, out var spark) && spark.Type == Shape.Streak)
                Assert.That(spark.Center.X, Is.LessThan(0));

        scene.Impact(Point, CMUImpactSurface.Stone, 0, 1);
        Assert.That(Count(scene, Shape.Streak, 1.08), Is.Zero);
        Assert.That(Count(scene, Shape.Chip, 1.08), Is.Positive);
    }

    [Test]
    public void AutomaticFireCannotEvictBlastAndColdBlastHasNoFireball()
    {
        var scene = new CMUCombatParticles();
        scene.Explosion(Point, 8, 0, true);
        for (var i = 0; i < 500; i++)
            scene.Muzzle(Point, Vector2.UnitX, 0, false);
        Assert.That(Count(scene, Shape.Blast, .2), Is.EqualTo(8));
        Assert.That(Count(scene, Shape.Flash, .2), Is.Zero);
        Assert.That(Count(scene, Shape.Cloud, 1.35), Is.Positive);
        scene.Explosion(Point, 4, 4, false);
        Assert.That(Count(scene, Shape.Blast, 4.2), Is.Zero);
        Assert.That(Count(scene, Shape.Pressure, 4.2), Is.Positive);
        Assert.That(Count(scene, Shape.Cloud, 8), Is.Zero);
    }

    [Test]
    public void FireIntensityChangesFlameHeight()
    {
        var low = Fire(Vector2.Zero, 13, 1, 1, 1.1);
        var high = Fire(Vector2.Zero, 13, 1, 4, 1.1);
        Assert.That(high.Size.Y, Is.GreaterThan(low.Size.Y));
        Assert.That(high.Hot, Is.True);
        Assert.That(Fire(Vector2.Zero, 13, 0, 4, 1.1).Hot, Is.False);
    }

    [TestCase("FloorSteel", CMUImpactSurface.Metal)]
    [TestCase("RMCPlanetDesertWaterShore0", CMUImpactSurface.Water)]
    [TestCase("FloorAstroSnow", CMUImpactSurface.Snow)]
    [TestCase("FloorAsteroidSand", CMUImpactSurface.Dust)]
    [TestCase("FloorWood", CMUImpactSurface.Wood)]
    [TestCase("ConcreteRoad", CMUImpactSurface.Stone)]
    public void FloorMaterials(string id, CMUImpactSurface expected)
        => Assert.That(CMUCombatParticleSystem.FloorMaterial(id), Is.EqualTo(expected));

    [Test]
    public void GroundChangesTheBlastAndResidueExpires()
    {
        var wet = new CMUCombatParticles();
        wet.Explosion(Point, 9, 0, true, CMUImpactSurface.Water);
        Assert.That(Count(wet, Shape.Ripple, .35), Is.EqualTo(3));
        Assert.That(Count(wet, Shape.Drop, .1), Is.Positive);
        Assert.That(Count(wet, Shape.Scorch, 1), Is.Zero);
        Assert.That(Count(wet, Shape.Ember, 1), Is.Zero);
        var deck = new CMUCombatParticles();
        deck.Explosion(Point, 9, 0, true, CMUImpactSurface.Metal, true);
        Assert.That(Count(deck, Shape.Ripple, .35), Is.Zero);
        Assert.That(Count(deck, Shape.Ember, 1), Is.Positive);
        Assert.That(Count(deck, Shape.Cloud, 4), Is.Positive);
        Assert.That(Count(deck, Shape.Scorch, 14), Is.Positive);
        for (var i = 0; i < Capacity; i++)
            Assert.That(deck.TrySample(i, 33, Point.MapId, out _), Is.False);
    }

    [Test]
    public void WindAtEmissionMovesSmokeButNotTheImpactMark()
    {
        var still = new CMUCombatParticles();
        var wind = new CMUCombatParticles { Wind = new Vector2(1, 0) };
        foreach (var fx in new[] { still, wind })
            fx.Impact(Point, CMUImpactSurface.Stone, 0, 0);
        wind.Wind = -Vector2.UnitX;
        var compared = 0;
        for (var i = 0; i < Capacity; i++)
        {
            if (!still.TrySample(i, .32, Point.MapId, out var a))
                continue;
            Assert.That(wind.TrySample(i, .32, Point.MapId, out var b), Is.True);
            if (a.Type == Shape.Cloud)
                Assert.That(b.Center.X, Is.GreaterThan(a.Center.X));
            else
                Assert.That(b.Center, Is.EqualTo(a.Center));
            compared++;
        }
        Assert.That(compared, Is.GreaterThan(5));
    }

    [Test]
    public void ReflectionFollowsTheOutgoingVectorAndArmorDoesNotBleed()
    {
        var fx = new CMUCombatParticles();
        fx.Impact(Point, CMUImpactSurface.Ricochet, 0, 0);
        Assert.That(Count(fx, Shape.Streak, .07), Is.Positive);
        for (var i = 0; i < Capacity; i++)
            if (fx.TrySample(i, .07, Point.MapId, out var s))
                Assert.That(s.Center.X, Is.Positive);
        fx.Impact(Point, CMUImpactSurface.Armor, 0, 1);
        Assert.That(Count(fx, Shape.Drop, 1.08), Is.Zero);
        Assert.That(Count(fx, Shape.Streak, 1.08), Is.Positive);
    }

    [Test]
    public void CoolingAndWildlifeRecoveryAreBounded()
    {
        var heat = 0f;
        for (var i = 0; i < 50; i++)
            heat = CMUCombatParticleSystem.HeatAfterShot(heat, .09);
        Assert.That(heat, Is.EqualTo(10));
        Assert.That(CMUCombatParticleSystem.HeatAfterShot(heat, 7), Is.EqualTo(1));
        Assert.That(CMUCombatParticleSystem.WildlifeRecovery(5), Is.Zero);
        Assert.That(CMUCombatParticleSystem.WildlifeRecovery(12.5), Is.EqualTo(.5f));
        Assert.That(CMUCombatParticleSystem.WildlifeRecovery(20), Is.EqualTo(1));
    }

    private static int Count(CMUCombatParticles scene, Shape type, double now)
    {
        var count = 0;
        for (var i = 0; i < Capacity; i++)
            if (scene.TrySample(i, now, Point.MapId, out var sample) && sample.Type == type)
                count++;
        return count;
    }
}
