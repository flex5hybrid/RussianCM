using System.Numerics;
using Content.Shared.CMU14.Lobby;
using Content.Client.CMU14.Lobby;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuSurveyCameraTest
{
    private static readonly Vector2 Tiles = new(400, 200);
    private static readonly Vector2 View = new(850, 440);

    private static void Near(Vector2 actual, Vector2 expected)
        => Assert.That(Vector2.Distance(actual, expected), Is.LessThan(0.001f),
            $"Expected {expected}, received {actual}");

    [Test]
    public void CursorAnchorAndPinSurviveZoomPanAndPortraitResize()
    {
        var survey = new CmuSurveyModel();
        var camera = survey.Camera;
        camera.Resize(View, Tiles);
        var cursor = new Vector2(345, 280);
        var mark = new Vector2(0.4f, 0.65f);
        survey.Mark(camera.Unproject(cursor), "NAV");
        Assert.That(survey.Pin.HasValue, Is.True);
        var pin = survey.Pin.GetValueOrDefault();
        Near(pin, mark);

        camera.Magnify(2.5f, cursor);
        Near(camera.Project(pin), cursor);
        Near(camera.Unproject(cursor), mark);
        Near(camera.Extent, new Vector2(2000, 1000));

        var drag = new Vector2(-100, 60);
        camera.Pan(drag);
        Near(camera.Project(pin), cursor + drag);
        Near(camera.Unproject(cursor + drag), mark);

        camera.Resize(new Vector2(450, 840), Tiles);
        Near(camera.Extent, new Vector2(1000, 500));
        Near(camera.Project(pin), new Vector2(135, 495));
        Near(camera.Unproject(new Vector2(135, 495)), mark);
        Assert.That(camera.Zoom, Is.EqualTo(2.5f));

        var orientation = CmuOrbitPlot.SurveyOrientation(pin);
        Assert.That(CmuOrbitPlot.TryProjectPoint(mark, orientation, View, 120, out var plotted), Is.True);
        Near(plotted, View / 2);
    }

    [Test]
    public void PanStopsAtMarginsAndZoomStopsAtBothLimits()
    {
        var camera = new CmuSurveyCamera();
        camera.Resize(View, Tiles);
        camera.Magnify(100, View / 2);
        Assert.That(camera.Zoom, Is.EqualTo(12f));
        camera.Pan(new Vector2(100000));
        Near(camera.Project(Vector2.Zero), new Vector2(25, 20));
        camera.Pan(new Vector2(-100000));
        Near(camera.Project(Vector2.One), View - new Vector2(25, 20));

        camera.Magnify(0.001f, View - new Vector2(25, 20));
        camera.Pan(new Vector2(250));
        Assert.That(camera.Zoom, Is.EqualTo(1f));
        Near(camera.Center, new Vector2(0.5f));
        Near(camera.Project(Vector2.Zero), new Vector2(25, 20));
        Near(camera.Project(Vector2.One), View - new Vector2(25, 20));
    }

    [Test]
    public void EdgeLabelsRemainInsideAndPaddingCannotReplaceAMeasurement()
    {
        var survey = new CmuSurveyModel { Measure = true };
        var camera = survey.Camera;
        camera.Resize(View, Tiles);
        var first = camera.Unproject(new Vector2(25, 20));
        var last = camera.Unproject(new Vector2(825, 420));
        Assert.That(CmuSurveyCamera.Sector(first), Is.EqualTo("A1"));
        Assert.That(CmuSurveyCamera.Sector(last), Is.EqualTo("H8"));
        survey.Mark(first, "A1");
        survey.Mark(last);
        survey.Mark(camera.Unproject(new Vector2(24, 20)));
        survey.Mark(camera.Unproject(new Vector2(825, 421)));
        Assert.That(survey.Pin, Is.EqualTo(Vector2.Zero));
        Assert.That(survey.End, Is.EqualTo(Vector2.One));
        Assert.That(survey.SiteName, Is.EqualTo("A1"));

        camera.Focus(new Vector2(0.25f, 0.75f), 8);
        Assert.That(camera.Distance(first, last), Is.EqualTo(Tiles.Length()).Within(0.001f));
        Assert.That(camera.Distance(first, new Vector2(0.0075f, 0.02f)), Is.EqualTo(5f).Within(0.001f));
    }

    [Test]
    public void CollapsedViewportRecoversWithoutInvalidCoordinates()
    {
        var camera = new CmuSurveyCamera();
        camera.Resize(Vector2.Zero, Vector2.Zero);
        Near(camera.Extent, Vector2.One);
        Near(camera.Unproject(camera.Project(Vector2.One)), Vector2.One);
        camera.Resize(View, Tiles);
        Near(camera.Project(new Vector2(0.5f)), View / 2);
    }

    [Test]
    public void DefaultOrbitShowsEveryCornerAndAimCentersEachOne()
    {
        var initial = new Vector2(0, 0.25f);
        foreach (var mark in new[] { Vector2.Zero, Vector2.UnitX, Vector2.UnitY, Vector2.One })
        {
            Assert.That(CmuOrbitPlot.TryProjectPoint(mark, initial, View, 120, out var point), Is.True);
            Assert.That(point.X > View.X / 2, Is.EqualTo(mark.X > 0.5f));
            Assert.That(point.Y > View.Y / 2, Is.EqualTo(mark.Y > 0.5f));
            Assert.That(Vector2.Distance(point, View / 2), Is.LessThan(120f));
            var orientation = CmuOrbitPlot.SurveyOrientation(mark);
            Assert.That(CmuOrbitPlot.TryProjectPoint(mark, orientation, View, 120, out var centered), Is.True);
            Near(centered, View / 2);
        }
    }

    [Test]
    public void SamePlanetPreservesPlanningButNewPlanetDropsItAndRecomputesForces()
    {
        var model = new CmuSurveyModel();
        var chart = new CmuLobbySurveyPrototype { Texture = "test", Govfor = new Vector2(0.3f, 0.2f) };
        var first = new LobbyOrbitInfo
        {
            MapId = "planet",
            Govfor = new LobbyOrbitSide { PlatoonId = "USCM", InShip = false }
        };
        model.Update(first, "one", chart);
        model.Camera.Resize(View, Tiles);
        model.Camera.Focus(new Vector2(0.4f), 3);
        model.Measure = true;
        model.Mark(Vector2.Zero, "South");
        model.Mark(Vector2.One);
        Assert.That(model.Base(true), Is.EqualTo(chart.Govfor));
        Assert.That(model.Base(false), Is.Null);

        model.Update(first with { Govfor = first.Govfor with { InShip = true } }, "one", chart);
        Assert.That(model.Base(true), Is.Null);
        Assert.That(model.Pin, Is.EqualTo(Vector2.Zero));
        Assert.That(model.End, Is.EqualTo(Vector2.One));
        Assert.That(model.Camera.Zoom, Is.EqualTo(3));
        model.Update(first with { MapId = "new" }, "two", new CmuLobbySurveyPrototype { Texture = "test2" });
        Assert.That(model.Pin, Is.Null);
        Assert.That(model.End, Is.Null);
        Assert.That(model.SiteName, Is.Null);
        Assert.That(model.Measure, Is.False);
        Assert.That(model.Camera.Zoom, Is.EqualTo(1));
        Assert.That(model.Base(true), Is.Null);
    }

    [Test]
    public void OrbitCullsFarSideAndClippedMarkers()
    {
        var facingAway = new Vector2(MathF.PI, 0);
        Assert.That(CmuOrbitPlot.TryProjectPoint(new Vector2(0.5f), facingAway, View, 120, out _), Is.False);
        Assert.That(CmuOrbitPlot.TryProjectPoint(Vector2.Zero, new Vector2(0, 0.25f),
            new Vector2(100), 180, out _), Is.False);
    }
}
