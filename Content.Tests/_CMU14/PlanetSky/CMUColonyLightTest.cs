using Content.Client.CMU14.PlanetSky;
using NUnit.Framework;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUColonyLightTest
{
    [TestCase(0)]
    [TestCase(127)]
    [TestCase(255)]
    public void StreetlightsFollowTheSunWithoutMidnightBlink(int seed)
    {
        Assert.That(CMUColonyLightSystem.StreetGain(0, seed), Is.EqualTo(1));
        Assert.That(CMUColonyLightSystem.StreetGain(1, seed), Is.EqualTo(1));
        Assert.That(CMUColonyLightSystem.StreetGain(.5f, seed), Is.Zero);
        var previous = 0f;
        for (var i = 450; i <= 900; i++)
        {
            var current = CMUColonyLightSystem.StreetGain(i / 900f, seed);
            Assert.That(current - previous, Is.InRange(0f, .03f));
            Assert.That(CMUColonyLightSystem.StreetGain(1 - i / 900f, seed), Is.EqualTo(current).Within(.0001f));
            previous = current;
        }
    }

    [Test]
    public void StreetlightsSwitchInSequence()
    {
        Assert.That(CMUColonyLightSystem.StreetGain(.75f, 0), Is.LessThan(CMUColonyLightSystem.StreetGain(.75f, 255)));
    }

    [Test]
    public void FlickerKeepsFlamesSoftAndFaultsBrief()
    {
        var faults = 0;
        for (var i = 0; i < 600; i++)
        {
            var fire = CMUColonyLightSystem.FireGain(i * .1f, 5);
            Assert.That(fire, Is.InRange(.89f, 1.11f));
            var lamp = CMUColonyLightSystem.FaultGain(i * .1f, 5);
            Assert.That(lamp, Is.InRange(.44f, 1f));
            if (lamp < .99f)
                faults++;
        }
        Assert.That(faults, Is.InRange(1, 100));
    }
}
