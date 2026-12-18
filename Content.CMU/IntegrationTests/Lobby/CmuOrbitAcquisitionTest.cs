using System.Numerics;
using Content.Client.CMU14.Lobby;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuOrbitAcquisitionTest
{
    [Test]
    public void OldContactFadesBeforeSearchAndContactsFollowTheBeam()
    {
        var scan = new CmuOrbitAcquisition();
        Assert.That(scan.Active, Is.False);
        scan.Begin(true);
        Assert.That(scan.Stage, Is.EqualTo(CmuOrbitStage.Lost));
        Assert.That(scan.Contacts, Is.Zero);
        scan.Advance(0.17f);
        var old = scan.Shader(1);
        Assert.That(old.Z, Is.InRange(0.20f, 0.30f));
        Assert.That(old.Y, Is.Positive);
        scan.Advance(0.27f);
        Assert.That(scan.Stage, Is.EqualTo(CmuOrbitStage.Search));
        Assert.That(scan.Shader(1).Z, Is.Zero);
        scan.Advance(0.8f);
        Assert.That(scan.Stage, Is.EqualTo(CmuOrbitStage.Sweep));
        var before = scan.Shader(1).X;
        scan.Advance(1.2f);
        Assert.That(scan.Shader(1).X, Is.GreaterThan(before).And.LessThan(1));
        Assert.That(scan.Contacts, Is.Zero);
        scan.Advance(0.48f);
        Assert.That(scan.Stage, Is.EqualTo(CmuOrbitStage.Lock));
        Assert.That(scan.Contacts, Is.Positive);
        Assert.That(scan.Shader(1), Is.EqualTo(new Vector4(1, 0, 1, 0)));
        scan.Advance(0.9f);
        Assert.That(scan.Stage, Is.EqualTo(CmuOrbitStage.Idle));
        Assert.That(scan.Contacts, Is.EqualTo(1));
    }

    [Test]
    public void RestartSkipAndLargeStepCannotResurrectAnOldContact()
    {
        var scan = new CmuOrbitAcquisition();
        scan.Begin(false);
        Assert.That(scan.Stage, Is.EqualTo(CmuOrbitStage.Search));
        scan.Advance(1.4f);
        scan.Begin(false);
        Assert.That(scan.Progress, Is.Zero);
        Assert.That(scan.Shader(1).X, Is.Zero);
        Assert.That(scan.Contacts, Is.Zero);
        scan.Finish();
        scan.Advance(10);
        Assert.That(scan.Active, Is.False);
        Assert.That(scan.Shader(1).Y, Is.Zero);
        scan.Begin(true);
        scan.Advance(10);
        Assert.That(scan.Active, Is.False);
        Assert.That(scan.Contacts, Is.EqualTo(1));
    }

    [Test]
    public void DuplicateOperationsKeepTheirAxisAndAscaniusHoldsItsDaySide()
    {
        Assert.That(CmuOrbitProfile.For("hybrisaprospera"), Is.EqualTo(CmuOrbitProfile.For("hybrisametro")));
        Assert.That(CmuOrbitProfile.For("StableGarrisonReduxDistress"), Is.EqualTo(CmuOrbitProfile.For("StableGarrisonRedux")));
        Assert.That(CmuOrbitProfile.For("hopesretreat").Spin, Is.Zero);
        Assert.That(CmuOrbitProfile.For("Sheperds").Spin, Is.Positive);
        Assert.That(CmuOrbitProfile.For("auShivas").Spin, Is.Negative);
        Assert.That(CmuOrbitProfile.For("auShivas").Axis, Is.Not.EqualTo(CmuOrbitProfile.For("CMUCharonsCrucible").Axis));
    }

    [TestCase("CMUCharonsCrucible")]
    [TestCase("auShivas")]
    [TestCase("aucorsat")]
    [TestCase("CMUVaradero")]
    [TestCase("LV624")]
    public void AxialTiltRotatesMarkersWithoutChangingTheirAim(string id)
    {
        var profile = CmuOrbitProfile.For(id);
        var view = new Vector2(720, 420);
        var r = 122 * profile.Size;
        var point = new Vector2(0.85f, 0.5f);
        var reset = new Vector2(0, 0.25f);
        Assert.That(CmuOrbitPlot.TryProjectPoint(point, reset, view, r, out var flat, 0), Is.True);
        Assert.That(CmuOrbitPlot.TryProjectPoint(point, reset, view, r, out var tilted, profile.Axis), Is.True);
        var delta = Vector2.Transform(flat - view / 2, Matrix3x2.CreateRotation(-profile.Axis));
        Assert.That(Vector2.Distance(tilted, view / 2 + delta), Is.LessThan(0.001f));
        var aim = CmuOrbitPlot.SurveyOrientation(point);
        Assert.That(CmuOrbitPlot.TryProjectPoint(point, aim, view, r, out var target, profile.Axis), Is.True);
        Assert.That(Vector2.Distance(target, view / 2), Is.LessThan(0.001f));
    }
}
