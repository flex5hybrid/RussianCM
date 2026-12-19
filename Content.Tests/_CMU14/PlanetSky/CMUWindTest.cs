using System.Numerics;
using Content.Client.CMU14.PlanetSky;
using NUnit.Framework;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUWindTest
{
    [TestCase(0f)]
    [TestCase(.48f)]
    [TestCase(1f)]
    public void CloudMotionFollowsParticleVelocity(float storm)
    {
        const float dt = .0625f;
        for (var second = 1; second < 900; second++)
        {
            var wind = CMUWindSystem.Flow(second, storm).Velocity;
            var before = CMUWindSystem.Flow(second - dt, storm).Drift;
            var after = CMUWindSystem.Flow(second + dt, storm).Drift;
            Assert.That(Vector2.Distance((after - before) / (2 * dt), wind), Is.LessThan(.003f));
            Assert.That(wind.Length(), Is.InRange(.08f, 1.5f));
        }
    }

    [Test]
    public void WeatherChangesDoNotTeleportCloudsLateInRound()
    {
        var clear = CMUWindSystem.Flow(7200, 0);
        var storm = CMUWindSystem.Flow(7200, 1);
        Assert.That(Vector2.Distance(clear.Drift, storm.Drift), Is.LessThan(.43f));
        Assert.That(CMUWindSystem.Flow(0, 1).Velocity.X, Is.GreaterThan(CMUWindSystem.Flow(0, 0).Velocity.X));
    }
}
