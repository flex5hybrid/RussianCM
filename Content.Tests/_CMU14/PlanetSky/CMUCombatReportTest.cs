using System.Numerics;
using Content.Client.CMU14.Audio;
using Content.Shared.CMU14.Audio;
using NUnit.Framework;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUCombatReportTest
{
    private static CMUReportMix Mix(float distance, bool inside = false, bool source = false,
        bool floor = false, float walls = 0, string? zone = null, CMUReportKind kind = CMUReportKind.Rifle)
    {
        return CMUReportMix.Calculate(kind, distance, 15, 55, source, inside, floor, walls, zone);
    }

    [Test]
    public void FlyByTracksTheSideOfTheListenerAndSkipsApproachingOrSlowRounds()
    {
        var velocity = new Vector2(30, 0);
        const float tick = 1 / 30f;
        Assert.That(CMUCombatReportSystem.NearPass(new(.2f, -.7f), velocity, tick, out var side), Is.True);
        Assert.That(side.X, Is.EqualTo(0).Within(.001f));
        Assert.That(side.Y, Is.EqualTo(-.7f).Within(.001f));
        Assert.That(CMUCombatReportSystem.NearPass(new(-.5f, .7f), velocity, tick, out _), Is.False);
        Assert.That(CMUCombatReportSystem.NearPass(new(1.2f, .7f), velocity, tick, out _), Is.False);
        Assert.That(CMUCombatReportSystem.NearPass(new(.2f, 2.2f), velocity, tick, out _), Is.False);
        Assert.That(CMUCombatReportSystem.NearPass(new(.1f, .7f), new(5, 0), tick, out _), Is.False);
        Assert.That(CMUCombatReportSystem.NearPass(new(.1f, 0), velocity, tick, out _), Is.False);
    }

    [Test]
    public void AmbientHearingRecoversSmoothlyAndNeverMutes()
    {
        Assert.That(CMUCombatReportSystem.RecoveryGain(2f), Is.EqualTo(.25f));
        Assert.That(CMUCombatReportSystem.RecoveryGain(-.1f), Is.EqualTo(1f));
        var last = .25f;
        for (var i = 14; i >= 0; i--)
        {
            var gain = CMUCombatReportSystem.RecoveryGain(i * .1f);
            Assert.That(gain, Is.GreaterThan(last));
            last = gain;
        }
    }

    [TestCase(CMUReportKind.Rifle, "thump")]
    [TestCase(CMUReportKind.Shell, "buried")]
    public void FloorTransmissionDistinguishesShaftsFromSealedDecks(CMUReportKind kind, string sealedClip)
    {
        CMUReportMix Path(int levels, int barriers, float near = 0f) =>
            CMUReportMix.Calculate(kind, 5, near, 55, false, false, true, 0, null, levels, barriers);

        Assert.That(Path(1, 0, 15f).Body, Is.Null, "Direct projection already covers this part of an open stairwell");
        Assert.That(Path(1, 0, 5f).Body, Is.Null, "Projection radius includes its exact boundary");
        Assert.That(Path(1, 1).Body, Is.EqualTo(sealedClip));
        Assert.That(Path(1, 1).Gain, Is.LessThan(Path(1, 0).Gain));
        Assert.That(Path(2, 1).Gain, Is.LessThan(Path(1, 1).Gain));
        Assert.That(Path(2, 2).Gain, Is.LessThan(Path(2, 1).Gain));
        Assert.That(Path(2, 2).Pitch, Is.LessThan(Path(2, 0).Pitch));
    }

    [TestCase(6, null)]
    [TestCase(14, null)]
    [TestCase(15, "rifle")]
    [TestCase(31, "rifle")]
    [TestCase(33, "roll")]
    [TestCase(54, "roll")]
    [TestCase(56, null)]
    public void DirectShotHasNoDuplicateAttack(int distance, string? body)
    {
        Assert.That(Mix(distance).Body, Is.EqualTo(body));
        if (distance > 55)
            Assert.That(Mix(distance).EchoGain, Is.Zero);
    }

    [Test]
    public void DistantReportsRetainTheListeningEnvironment()
    {
        Assert.That(Mix(46, zone: "leaves").Gain, Is.LessThan(Mix(46).Gain));
        Assert.That(Mix(46).Gain, Is.LessThan(Mix(46, zone: "traffic").Gain));
        Assert.That(Mix(46, zone: "karst").Pitch, Is.LessThan(Mix(46).Pitch));
    }

    [TestCase(false, "leaves", "woods")]
    [TestCase(false, "traffic", "street")]
    [TestCase(true, "karst", "cave")]
    [TestCase(true, "traffic", "room")]
    [TestCase(false, null, "field")]
    public void ReflectionsDependOnListener(bool inside, string? zone, string expected)
    {
        var mix = Mix(4, inside, zone: zone);
        Assert.That(mix.Echo, Is.EqualTo(expected));
        Assert.That(mix.EchoGain, Is.Positive);
    }

    [TestCase(CMUReportKind.Light, "light", "roll", "thump")]
    [TestCase(CMUReportKind.Rifle, "rifle", "roll", "thump")]
    [TestCase(CMUReportKind.Heavy, "heavy", "roll", "thump")]
    [TestCase(CMUReportKind.Blast, "blast", "thunder", "buried")]
    [TestCase(CMUReportKind.Shell, "shell", "thunder", "buried")]
    public void Propagation(CMUReportKind kind, string direct, string far, string blocked)
    {
        Assert.That(Mix(18, kind: kind).Body, Is.EqualTo(direct));
        Assert.That(Mix(42, kind: kind).Body, Is.EqualTo(far));
        Assert.That(Mix(42, inside: true, kind: kind).Body, Is.EqualTo(blocked));
        Assert.That(Mix(42, source: true, kind: kind).Body, Is.EqualTo(blocked));
        Assert.That(Mix(42, walls: 1, kind: kind).Body, Is.EqualTo(blocked));
        Assert.That(Mix(42, floor: true, kind: kind).Body, Is.EqualTo(blocked));
        Assert.That(Mix(42, floor: true, kind: kind).Gain, Is.LessThan(Mix(42, inside: true, kind: kind).Gain));
        Assert.That(Mix(42, inside: true, kind: kind).Gain, Is.LessThan(Mix(42, kind: kind).Gain));
        Assert.That(Mix(42, kind: kind).EchoGain, Is.Zero);
        for (var i = 16; i < 55; i++)
        {
            Assert.That(Mix(i, kind: kind).Gain, Is.LessThan(Mix(i - 1, kind: kind).Gain));
            Assert.That(CMUReportMix.Delay(i), Is.GreaterThan(CMUReportMix.Delay(i - 1)));
        }
    }
}
