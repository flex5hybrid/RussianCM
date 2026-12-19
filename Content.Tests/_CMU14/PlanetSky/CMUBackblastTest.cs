using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using Content.Shared.Projectiles;
using NUnit.Framework;
using Robust.Shared.Map;
using static Content.Client.CMU14.PlanetSky.CMUCombatParticles;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUBackblastTest
{
    private static readonly MapCoordinates Origin = new(3, -2, new MapId(4));

    [TestCase(1, 0, 2.6f)]
    [TestCase(0, -1, 2.6f)]
    [TestCase(-1, 1, .54f)]
    public void JetExpandsBehindTheTubeThenCools(int x, int y, float reach)
    {
        var scene = new CMUCombatParticles();
        var forward = Vector2.Normalize(new Vector2(x, y));
        scene.Backblast(Origin, -forward, reach, 1, CMUImpactSurface.Dust, true);
        var jets = 0;
        var smoke = 0;
        for (var i = 0; i < Capacity; i++)
        {
            if (scene.TrySample(i, 1.13, Origin.MapId, out var jet) && jet.Type == Shape.Blast)
            {
                jets++;
                var rearward = Vector2.Dot(Origin.Position - jet.Center, forward);
                Assert.That(rearward, Is.InRange(.01f, reach));
            }

            if (scene.TrySample(i, 1.9, Origin.MapId, out var plume))
            {
                Assert.That(plume.Hot, Is.False);
                if (plume.Type == Shape.Cloud)
                    smoke++;
            }
            Assert.That(scene.TrySample(i, 4, Origin.MapId, out _), Is.False);
        }
        Assert.That(jets, Is.Positive);
        Assert.That(smoke, Is.Positive);
    }

    [Test]
    public void AccessibleLaunchLeavesSmokeAndWaterWashWithoutFlash()
    {
        var scene = new CMUCombatParticles();
        scene.Backblast(Origin, -Vector2.UnitX, 2.6f, 0, CMUImpactSurface.Water, false);
        var ripples = 0;
        for (var i = 0; i < Capacity; i++)
        {
            if (scene.TrySample(i, .05, Origin.MapId, out var jet))
                Assert.That(jet.Hot, Is.False);
            if (scene.TrySample(i, .24, Origin.MapId, out var wash) && wash.Type == Shape.Ripple)
                ripples++;
        }

        Assert.That(ripples, Is.Positive);
    }
}
