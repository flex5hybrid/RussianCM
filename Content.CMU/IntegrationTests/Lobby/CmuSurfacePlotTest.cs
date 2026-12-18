using Content.Client.CMU14.Lobby;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuSurfacePlotTest
{
    [Test]
    public void NavigatorIsHiddenWhenUnnecessaryOrTooSmall()
    {
        var view = new Vector2(720, 460);
        var tiles = new Vector2(400, 200);
        Assert.That(CmuSurfacePlot.NavigatorBounds(view, tiles, 1.9f), Is.Null);
        Assert.That(CmuSurfacePlot.NavigatorBounds(new Vector2(250, 220), tiles, 12), Is.Null);
        Assert.That(CmuSurfacePlot.NavigatorBounds(view, new Vector2(500, 20), 12), Is.Null);
    }

    [TestCase(400, 200)]
    [TestCase(200, 400)]
    public void InsetTracksFullMapAndDraggingOutsideClamps(int width, int height)
    {
        var view = new Vector2(720, 460);
        var tiles = new Vector2(width, height);
        var bounds = CmuSurfacePlot.NavigatorBounds(view, tiles, 4);
        Assert.That(bounds.HasValue, Is.True);
        var box = bounds.GetValueOrDefault();
        Assert.That(box.Width / box.Height, Is.EqualTo(tiles.X / tiles.Y).Within(0.001f));
        Assert.That(box.Right, Is.LessThan(view.X));
        Assert.That(box.Bottom, Is.LessThan(view.Y));
        Assert.That(CmuSurfacePlot.NavigatorPoint(box, box.TopLeft - Vector2.One), Is.EqualTo(Vector2.Zero));
        Assert.That(CmuSurfacePlot.NavigatorPoint(box, box.BottomRight + Vector2.One), Is.EqualTo(Vector2.One));

        var map = new CmuSurveyCamera();
        map.Resize(view, tiles);
        var waypoint = new Vector2(0.6f, 0.4f);
        var at = CmuSurfacePlot.NavigatorPoint(box, box.TopLeft + waypoint * box.Size);
        map.Focus(at, 8);
        Assert.That(Vector2.Distance(map.Project(waypoint), view / 2), Is.LessThan(0.01f));
    }

    [Test]
    public void CroppingALegPreservesDirectionAtBothEdges()
    {
        var a = new Vector2(200, 120);
        var b = new Vector2(-100, -30);
        var view = new Vector2(100, 75);
        Assert.That(CmuSurfacePlot.ClipLeg(view, ref a, ref b), Is.True);
        Assert.That(Vector2.Distance(a, new Vector2(100, 70)), Is.LessThan(0.001f));
        Assert.That(Vector2.Distance(b, new Vector2(0, 20)), Is.LessThan(0.001f));
        a = new Vector2(101, 100);
        b = new Vector2(101, 0);
        Assert.That(CmuSurfacePlot.ClipLeg(view, ref a, ref b), Is.False);
    }

    [TestCase(1, 1)]
    [TestCase(319, 1)]
    [TestCase(319, 199)]
    [TestCase(1, 199)]
    public void CornerLabelsStayInsideWithoutHidingTheAnchor(int x, int y)
    {
        var view = new UIBox2(0, 0, 320, 200);
        var mark = new Vector2(x, y);
        var size = new Vector2(146, 24);
        Assert.That(CmuSurfacePlot.TryPlaceCaption(mark, size, view, [], 12, out var label), Is.True);
        Assert.That(view.Contains(label.TopLeft) && view.Contains(label.BottomRight), Is.True);
        Assert.That(label.Contains(mark), Is.False);
    }

    [Test]
    public void LabelsMoveAroundOccupiedRegionsOrDisappearWhenThereIsNoSpace()
    {
        var view = new UIBox2(0, 0, 400, 220);
        var size = new Vector2(108, 22);
        var occupied = new List<UIBox2> { new(0, 0, 400, 99), new(0, 121, 400, 220) };
        var mark = view.Center;
        Assert.That(CmuSurfacePlot.TryPlaceCaption(mark, size, view, occupied, 12, out _), Is.False);
        occupied.RemoveAt(1);
        Assert.That(CmuSurfacePlot.TryPlaceCaption(mark, size, view, occupied, 12, out var label), Is.True);
        Assert.That(label.Intersects(occupied[0]), Is.False);
        Assert.That(CmuSurfacePlot.TryPlaceCaption(mark, new Vector2(420, 22), view, [], 12, out _), Is.False);
    }
}
