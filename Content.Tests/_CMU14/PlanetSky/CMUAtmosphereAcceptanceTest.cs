using System.Numerics;
using Content.Client.CMU14.Audio;
using Content.Client.CMU14.PlanetSky;
using Content.Shared.Projectiles;
using NUnit.Framework;
using Robust.Shared.Map;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUAtmosphereAcceptanceTest
{
    [Test]
    public void OutdoorsFadesAtTheDoorAndStopsInCabins()
    {
        var first = CMUAmbienceMix.Approach(.1f, 0, .016f);
        Assert.That(first, Is.InRange(.08f, .0999f));
        Assert.That(CMUAmbienceMix.Approach(.1f, 0, .5f), Is.InRange(.009f, .012f));
        Assert.That(CMUAmbienceMix.Approach(.1f, 0, .5f, true), Is.Zero);
        Assert.That(CMUAmbienceMix.Approach(0, .1f, .5f), Is.InRange(.05f, .07f));
        foreach (var layer in new[] { "wind", "breakers" })
            Assert.That(CMUAmbienceMix.Master * CMUAmbienceMix.Trim(layer), Is.LessThan(.12f));
    }

    [TestCase("CMUAreaStableSewer")]
    [TestCase("CMUAreaStableBasement")]
    [TestCase("CMUAreaMcneilDeepCaves")]
    public void UndergroundAreasUseAnInteriorProfile(string area)
        => Assert.That(CMUColonySoundscape.AreaLayer(area), Is.EqualTo("karst"));

    [Test]
    public void NightParticlesDimAndLampsHaveOccasionalVisits()
    {
        Assert.That(CMUWindSystem.ParticleLight(0), Is.EqualTo(1));
        Assert.That(CMUWindSystem.ParticleLight(1), Is.LessThan(.3f));
        var visits = new int[4];
        for (var lamp = 1; lamp <= 100; lamp++)
        for (var second = 0; second < 360; second++)
        {
            var (count, fade) = CMUWindSystem.MothVisit(lamp, second);
            Assert.That(fade, Is.InRange(0f, 1f));
            visits[count]++;
        }
        Assert.That(visits[0], Is.GreaterThan(31000));
        Assert.That(visits[1], Is.GreaterThan(visits[2]));
        Assert.That(visits[2], Is.GreaterThan(visits[3]));
        Assert.That(visits[3], Is.Positive);
    }

    [TestCase("RMCXenoRunner", CMUImpactSurface.Flesh)]
    [TestCase("RMCXenoRavager", CMUImpactSurface.Flesh)]
    [TestCase("RMCXenoCrusher", CMUImpactSurface.Armor)]
    [TestCase("RMCXenoCrusherCharger", CMUImpactSurface.Armor)]
    [TestCase("RMCXenoRavagerHedgehog", CMUImpactSurface.Armor)]
    [TestCase("CMXenoWarriorBulwark", CMUImpactSurface.Armor)]
    public void HeavyCarapacesOnly(string id, CMUImpactSurface expected)
        => Assert.That(SharedProjectileSystem.XenoSurface(id), Is.EqualTo(expected));

    [Test]
    public void DelayedSmokeInheritsAircraftVelocity()
    {
        var point = new MapCoordinates(Vector2.Zero, new MapId(1));
        var still = new CMUCombatParticles();
        var moving = new CMUCombatParticles();
        still.Muzzle(point, Vector2.UnitY, 0, false);
        moving.Muzzle(point, Vector2.UnitY, 0, false, platformVelocity: new Vector2(8, 0));
        Assert.That(still.TrySample(5, .16, point.MapId, out var first), Is.True);
        Assert.That(moving.TrySample(5, .16, point.MapId, out var second), Is.True);
        Assert.That(second.Center.X - first.Center.X, Is.InRange(1.2f, 1.31f));
    }

    [Test]
    public void ChangingVehicleCameraKeepsExteriorRoofLighting()
    {
        var car = new EntityUid(1);
        var anchor = new EntityUid(2);
        Assert.That(Content.Client.Light.RoofOverlay.IsInteriorPeek(null, car, null), Is.False);
        Assert.That(Content.Client.Light.RoofOverlay.IsInteriorPeek(anchor, car, null), Is.False);
        Assert.That(Content.Client.Light.RoofOverlay.IsInteriorPeek(anchor, anchor, car), Is.True);
        Assert.That(Content.Client.Light.RoofOverlay.IsInteriorPeek(anchor, anchor, anchor), Is.False);
    }

    [Test]
    public void ChemicalFireKeepsItsFuelColor()
    {
        var green = CMUCombatParticles.FlameTint(Color.FromHex("#069420"));
        var blue = CMUCombatParticles.FlameTint(Color.FromHex("#00b8ff"));
        Assert.That(green.Y, Is.GreaterThan(green.Z));
        Assert.That(blue.Z, Is.GreaterThan(blue.X));
    }
}
