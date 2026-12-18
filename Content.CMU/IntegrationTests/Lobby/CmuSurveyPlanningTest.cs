using System.Numerics;
using Content.Client.CMU14.Lobby;
using Content.Shared.CMU14.Lobby;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuSurveyPlanningTest
{
    private static CmuSurveyModel Survey()
    {
        var model = new CmuSurveyModel();
        model.Update(new LobbyOrbitInfo
        {
            MapId = "colony",
            Govfor = new LobbyOrbitSide { PlatoonId = "USCM", InShip = false },
        }, "Colony", new CmuLobbySurveyPrototype
        {
            Texture = "ground",
            Govfor = new Vector2(0.4f, 0.2f),
            Sites =
            [
                new() { Name = "Pad", Position = Vector2.Zero, Landing = true },
                new() { Name = "Lift", Position = new Vector2(0.3f, 0.8f), Category = CmuSurveyKind.Transit, TargetZ = -1 },
            ],
            Levels =
            [
                new() { Z = 2, Texture = "roof" },
                new()
                {
                    Z = -1, Texture = "tunnels",
                    Sites = [new() { Name = "Bay", Position = new Vector2(0.75f), Category = CmuSurveyKind.Medical }],
                },
            ],
        });
        model.Camera.Resize(new Vector2(850, 440), new Vector2(400, 200));
        return model;
    }

    [Test]
    public void InspectingAStopDoesNotMoveTheOriginOfTheNextLeg()
    {
        var model = Survey();
        var pad = model.Sites[0];
        var lift = model.Sites[1];
        model.Routing = true;
        model.Mark(new Vector2(0.0005f, 0));
        model.SelectSite(pad);
        Assert.That(model.Route, Is.EqualTo(new[] { pad.Position }));
        Assert.That(model.RouteRevision, Is.EqualTo(2), "Naming a freehand stop must refresh the route list.");
        model.SelectSite(pad);
        model.Mark(new Vector2(0.001f, 0));
        model.Mark(new Vector2(float.NaN, 0));
        model.Mark(new Vector2(-0.1f, 1));
        Assert.That(model.RouteRevision, Is.EqualTo(2));
        model.SelectSite(lift);
        Assert.That(model.RouteLeg, Is.EqualTo(200).Within(0.001f)); // 120 by 160 tiles.
        model.InspectWaypoint(0);
        model.InspectWaypoint(-1);
        model.InspectWaypoint(int.MaxValue);
        Assert.That(model.Waypoint, Is.Zero);
        Assert.That(model.Selected, Is.SameAs(pad));
        Assert.That(model.SiteName, Is.EqualTo("Pad"));
        Assert.That(model.Pin, Is.EqualTo(pad.Position));
        Assert.That(model.RouteRevision, Is.EqualTo(3));
        model.Mark(new Vector2(0.3f, 0.5f));
        model.Camera.Focus(new Vector2(0.35f), 5);
        Assert.That(model.RouteLength, Is.EqualTo(260).Within(0.001f));
        Assert.That(model.RouteLeg, Is.EqualTo(60).Within(0.001f));
        Assert.That(model.Selected, Is.Null);
        Assert.That(model.RouteNames, Is.EqualTo(new[] { "Pad", "Lift", "" }));
        model.Undo();
        Assert.That(model.Selected, Is.SameAs(lift));
        Assert.That(model.RouteLength, Is.EqualTo(200).Within(0.001f));
        Assert.That(model.RouteRevision, Is.EqualTo(5));
    }

    [Test]
    public void ClosingRulerRestoresAnchorAndClearingOnlyTouchesTheActiveTool()
    {
        var model = Survey();
        var pad = model.Sites[0];
        var lift = model.Sites[1];
        model.SelectSite(pad);
        model.Measure = true;
        model.SelectSite(lift);
        Assert.That(model.Selected, Is.SameAs(lift));
        Assert.That(model.End, Is.EqualTo(lift.Position));
        model.Measure = false;
        Assert.That(model.End, Is.Null);
        Assert.That(model.OrbitEnd, Is.Null);
        Assert.That(model.Selected, Is.SameAs(pad));
        Assert.That(model.SiteName, Is.EqualTo(pad.Name));

        model.Routing = true;
        model.Mark(Vector2.One, "Top");
        model.Clear();
        Assert.That(model.RouteRevision, Is.EqualTo(2));
        Assert.That(model.Pin, Is.Null);
        Assert.That(model.Selected, Is.Null);
        Assert.That(model.Waypoint, Is.EqualTo(-1));
        model.Mark(Vector2.One, "Out");
        model.Measure = true;
        Assert.That(model.Routing, Is.False);
        Assert.That(model.End, Is.EqualTo(lift.Position));
        model.Measure = false;
        model.Mark(Vector2.UnitX);
        model.Measure = true;
        Assert.That(model.End, Is.Null);
        Assert.That(model.Selected, Is.Null);
        model.Clear();
        Assert.That(model.Pin, Is.Null);
        model.Routing = true;
        Assert.That(model.Measure, Is.False);
        Assert.That(model.Pin, Is.EqualTo(Vector2.One));
        Assert.That(model.SiteName, Is.EqualTo("Out"));
        Assert.That(model.RouteRevision, Is.EqualTo(3));
    }

    [Test]
    public void RepeatedVisitsRemainDistinctAndTheLimitCanBeUndone()
    {
        var model = Survey();
        model.Routing = true;
        model.Undo();
        Assert.That(CmuSurveyModel.MaxRoute, Is.EqualTo(24));
        for (var i = 0; i < CmuSurveyModel.MaxRoute; i++)
            model.Mark(i % 2 == 0 ? Vector2.Zero : Vector2.UnitX, i.ToString());

        Assert.That(model.AtLimit, Is.True);
        model.Mark(Vector2.One, "excess");
        Assert.That(model.Route.Count, Is.EqualTo(24));
        Assert.That(model.RouteNames.Count, Is.EqualTo(24));
        Assert.That(model.RouteRevision, Is.EqualTo(24));
        model.InspectWaypoint(2);
        Assert.That(model.OrbitWaypoint, Is.EqualTo(2));
        Assert.That(model.SiteName, Is.EqualTo("2"));
        model.Undo();
        Assert.That(model.AtLimit, Is.False);
        Assert.That(model.Waypoint, Is.EqualTo(22));
        model.Mark(Vector2.One, "final");
        Assert.That(model.RouteNames[^1], Is.EqualTo("final"));
        model.Mark(Vector2.One, "renamed");
        Assert.That(model.RouteRevision, Is.EqualTo(27));
        Assert.That(model.RouteNames[^1], Is.EqualTo("renamed"));
        Assert.That(model.Route.Count, Is.EqualTo(24));
        model.Clear();
        Assert.That(model.Route, Is.Empty);
        Assert.That(model.RouteNames, Is.Empty);
        Assert.That(model.RouteLength, Is.Zero);
        Assert.That(model.RouteLeg, Is.Zero);
    }

    [Test]
    public void FloorsShareTheCameraButOrbitOnlyReadsTheGroundPlan()
    {
        var model = Survey();
        Assert.That(model.AvailableLevels, Is.EqualTo(new[] { -1, 0, 2 }));
        model.Measure = true;
        model.SelectSite(model.Sites[0]);
        model.SelectSite(model.Sites[1]);
        model.Filter = CmuSurveyKind.Landing;
        Assert.That(model.Visible(model.Sites[0]), Is.True);
        Assert.That(model.Visible(model.Sites[1]), Is.False);
        model.Camera.Focus(new Vector2(0.35f), 3);
        var center = model.Camera.Center;
        Assert.That(model.SelectLevel(1), Is.False);
        Assert.That(model.Filter, Is.EqualTo(CmuSurveyKind.Landing));
        Assert.That(model.SelectLevel(-1), Is.True);
        Assert.That(model.Filter, Is.Null);
        Assert.That(model.Texture, Is.EqualTo("tunnels"));
        Assert.That(model.Pin, Is.Null);
        Assert.That(model.OrbitPin, Is.EqualTo(Vector2.Zero));
        Assert.That(model.OrbitEnd, Is.EqualTo(new Vector2(0.3f, 0.8f)));
        Assert.That(model.Base(true), Is.EqualTo(model.Chart!.Govfor));
        model.Routing = true;
        model.SelectSite(model.Sites[0]);
        model.Filter = CmuSurveyKind.Medical;
        model.Update(model.Info with { Govfor = new LobbyOrbitSide { PlatoonId = "UPP", InShip = true } },
            "Revised", model.Chart);
        Assert.That(model.Level, Is.EqualTo(-1));
        Assert.That(model.Filter, Is.EqualTo(CmuSurveyKind.Medical));
        Assert.That(model.SiteName, Is.EqualTo("Bay"));
        Assert.That(model.Base(true), Is.Null);
        Assert.That(model.OrbitRoute, Is.Empty);
        Assert.That(model.OrbitWaypoint, Is.EqualTo(-1));
        Assert.That(model.OrbitPin, Is.Null);
        model.SelectLevel(0);
        model.Mark(Vector2.UnitX, "Ground");
        model.SelectLevel(-1);
        Assert.That(model.Pin, Is.EqualTo(new Vector2(0.75f)));
        Assert.That(model.OrbitRoute, Is.EqualTo(new[] { Vector2.UnitX }));
        Assert.That(model.Camera.Center, Is.EqualTo(center));
        Assert.That(model.Camera.Zoom, Is.EqualTo(3));

        model.Filter = CmuSurveyKind.Transit;
        model.Update(new LobbyOrbitInfo { MapId = "another" }, "New", new CmuLobbySurveyPrototype { Texture = "plain" });
        Assert.That(model.AvailableLevels, Is.EqualTo(new[] { 0 }));
        Assert.That(model.Level, Is.Zero);
        Assert.That(model.Filter, Is.Null);
        Assert.That(model.Routing, Is.False);
        Assert.That(model.Pin, Is.Null);
        Assert.That(model.OrbitRoute, Is.Empty);
        Assert.That(model.Camera.Zoom, Is.EqualTo(1));
        Assert.That(model.SelectLevel(-1), Is.False);
    }
}
