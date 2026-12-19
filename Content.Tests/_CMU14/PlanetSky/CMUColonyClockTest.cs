using System;
using Content.Shared.CMU14.PlanetSky;
using Content.Server.CMU14.Vehicle;
using NUnit.Framework;
using Robust.Shared.Audio;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUColonyClockTest
{
    [TestCase(0, 0, 0.2f)]
    [TestCase(300, 1, 0.533333f)]
    [TestCase(600, 2, 0.866667f)]
    [TestCase(720, 2, 0f)]
    [TestCase(900, 3, 0.2f)]
    [TestCase(1800, 6, 0.2f)]
    public void SolarTimeTracksRound(int seconds, int shift, float sun)
    {
        var elapsed = TimeSpan.FromSeconds(seconds);
        Assert.That(CMUColonyClock.ShiftIndex(elapsed), Is.EqualTo(shift));
        Assert.That(CMUColonyClock.SolarTime(elapsed), Is.EqualTo(sun).Within(0.00001f));
    }

    [Test]
    public void QuotaChecksDoNotDrift()
    {
        var start = TimeSpan.FromSeconds(73);
        var issued = CMUColonyClock.NextShift(start, start + TimeSpan.FromMilliseconds(500), 300);
        var due = CMUColonyClock.NextShift(start, issued + TimeSpan.FromSeconds(1), 1200);
        Assert.That(issued - start, Is.EqualTo(TimeSpan.FromMinutes(5)));
        Assert.That(due - start, Is.EqualTo(TimeSpan.FromMinutes(25)));
    }

    [TestCase(0, false)]
    [TestCase(1, false)]
    [TestCase(2, true)]
    [TestCase(3, false)]
    [TestCase(4, true)]
    public void DebtIsDueEveryOtherDawn(int days, bool due)
    {
        Assert.That(CMUColonyClock.StartingDebtDue(days), Is.EqualTo(due));
    }

    [Test]
    public void SilencedAndSilentGunsHaveNoDistantReport()
    {
        var sound = new SoundPathSpecifier("/Audio/CMU14/Colony/report.ogg");
        var quiet = new SoundPathSpecifier("/Audio/CMU14/Colony/report.ogg", AudioParams.Default.WithMaxDistance(6));
        Assert.That(CMUGunDistantSoundSystem.HasDistantReport(sound), Is.True);
        Assert.That(CMUGunDistantSoundSystem.HasDistantReport(quiet), Is.False);
        Assert.That(CMUGunDistantSoundSystem.HasDistantReport(null), Is.False);
    }
}
