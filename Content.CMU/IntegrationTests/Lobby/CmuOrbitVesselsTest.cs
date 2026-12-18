using System.Numerics;
using Content.Client.CMU14.Lobby;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuOrbitVesselsTest
{
    [Test]
    public void ContactsFollowShaderTraceOnOppositeSides()
    {
        for (var i = 0; i < 120; i++)
        {
            var angle = MathF.Tau * i / 120;
            var point = CmuOrbitPlot.VesselTrack(angle);
            var other = CmuOrbitPlot.VesselTrack(angle + MathF.PI);
            Assert.That(Vector3.Distance(other, -point), Is.LessThan(0.00001f));

            // Inverse transform and ellipse equation as drawn by lobby_orbit.swsl.
            var orbit = new Vector2(0.909f * point.X - 0.417f * point.Y,
                0.417f * point.X + 0.909f * point.Y);
            var normalized = orbit * new Vector2(0.54348f, 1.96078f);
            Assert.That(normalized.Length(), Is.EqualTo(1).Within(0.001f));
            Assert.That(orbit.Y, Is.EqualTo(0.51f * point.Z).Within(0.001f));
        }
    }

    [Test]
    public void NearAndFarCrossingsAreInsideLimb()
    {
        var near = CmuOrbitPlot.VesselTrack(MathF.PI / 2);
        var far = CmuOrbitPlot.VesselTrack(3 * MathF.PI / 2);
        Assert.That(near.Z, Is.Positive);
        Assert.That(far.Z, Is.Negative);
        Assert.That(new Vector2(near.X, near.Y).Length(), Is.LessThan(1));
        Assert.That(new Vector2(far.X, far.Y).Length(), Is.LessThan(1));
    }

    [TestCase(175, 155)]
    [TestCase(320, 680)]
    [TestCase(500, 460)]
    [TestCase(850, 360)]
    public void BothShipsRemainReachableWithoutMotion(int width, int height)
    {
        for (var i = 0; i <= 15; i++)
        {
            var zoom = 0.65f + 0.05f * i;
            var phase = CmuOrbitPlot.RestingVesselAngle(zoom);
            var radius = MathF.Min(width * 0.274f, height * 0.337f) * zoom;
            for (var index = 0; index < 2; index++)
            {
                var point = CmuOrbitPlot.VesselTrack(phase + index * MathF.PI);
                var offset = new Vector2(point.X, point.Y) * radius;
                Assert.That(offset.Length(), Is.GreaterThan(radius + 5));
                Assert.That(MathF.Abs(offset.X), Is.LessThan(width / 2f - 5));
                Assert.That(MathF.Abs(offset.Y), Is.LessThan(height / 2f - 5));
            }
        }
    }
}
