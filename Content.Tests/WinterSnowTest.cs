using System.Collections.Generic;
using Content.Shared._RMC14.Weather;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests;

[TestFixture]
public sealed class WinterSnowTest
{
    [Test]
    public void EveryLayerSlowsMovementWithoutBlockingIt() // RuCM changes — CFB-04
    {
        Assert.That(SnowLayers.Speed(0), Is.EqualTo(1f));
        for (var depth = 1; depth <= SnowLayers.Maximum; depth++)
        {
            Assert.That(SnowLayers.Speed(depth), Is.LessThan(SnowLayers.Speed(depth - 1)));
            Assert.That(SnowLayers.Speed(depth), Is.GreaterThan(0f)); // RuCM changes — CFB-04
        }
    }

    // RuCM changes — CFB-04: a heavier or larger mover retains more speed at the same depth.
    [Test]
    public void ResistantMoversKeepMoreSpeed()
    {
        Assert.That(SnowLayers.Speed(0, 0.65f), Is.EqualTo(1f));
        Assert.That(SnowLayers.Speed(8, 0.65f), Is.GreaterThan(SnowLayers.Speed(8)));
        Assert.That(SnowLayers.Speed(8, 0.8f), Is.GreaterThan(SnowLayers.Speed(8, 0.65f)));
    }

    [Test]
    public void OnlyDeepDriftsCushionLandingsAndClearingRemovesProtection()
    {
        for (var depth = 0; depth <= 8; depth++)
            Assert.That(SnowLayers.Cushions(depth), Is.EqualTo(depth >= 6));

        var tile = new Vector2i(-4, 7);
        Assert.That(SnowLayers.Cushions(SnowLayers.Depth(tile, 30, null)), Is.True);
        Assert.That(SnowLayers.Cushions(SnowLayers.Depth(tile, 30, 30)), Is.False);
    }

    [Test]
    public void ClearingResetsOnlyTheSelectedTileUntilFreshSnow()
    {
        var tile = new Vector2i(1, 2);
        var cover = new WinterSnowComponent { Snowfall = 70 };
        cover.ClearedAt[tile] = cover.Snowfall;
        Assert.That(cover.Depth(tile), Is.Zero);
        Assert.That(cover.Depth(Vector2i.Zero), Is.EqualTo(8));
        cover.Snowfall += 4;
        Assert.That(cover.Depth(tile), Is.EqualTo(1));
    }

    [Test]
    public void DriftsGrowUnevenlyAndSaturateWithoutLosingDepthOnPruning()
    {
        var heights = new HashSet<int>();
        for (var x = -16; x <= 16; x++)
        {
            var tile = new Vector2i(x, -3);
            Assert.That(SnowLayers.Depth(tile, 0, null), Is.EqualTo(1));
            heights.Add(SnowLayers.Depth(tile, 3, null));
            var previous = 0;
            for (var pulse = 0; pulse <= 30; pulse++)
            {
                var depth = SnowLayers.Depth(tile, 50 + pulse, 50);
                Assert.That(depth, Is.InRange(previous, previous + 1));
                previous = depth;
            }

            Assert.That(previous, Is.EqualTo(8));
            Assert.That(SnowLayers.Depth(tile, 80, null), Is.EqualTo(previous));
        }
        Assert.That(heights.Count, Is.GreaterThan(1));
    }

    [Test]
    public void UntouchedSnowFirstReachesEightAtMinuteThirty()
    {
        for (var x = -16; x <= 16; x++)
        {
            var tile = new Vector2i(x, 3);
            for (var minute = 0; minute < 30; minute++)
                Assert.That(SnowLayers.Depth(tile, minute, null), Is.InRange(1, 7));

            Assert.That(SnowLayers.Depth(tile, 30, null), Is.EqualTo(8));
            Assert.That(SnowLayers.Depth(tile, 59, 30), Is.EqualTo(7));
            Assert.That(SnowLayers.Depth(tile, 60, 30), Is.EqualTo(8));
        }
    }

    [Test]
    public void RepeatedCrossingsRemoveOneLayerAtATimeAndThePathRefills()
    {
        var cover = new WinterSnowComponent { Snowfall = 30 };
        var tile = new Vector2i(2, 4);
        for (var depth = 8; depth > 0; depth--)
        {
            for (var i = 0; i < 3; i++)
                cover.Cross(tile);
            Assert.That(cover.Depth(tile), Is.EqualTo(depth));
            cover.Cross(tile);
            Assert.That(cover.Depth(tile), Is.EqualTo(depth - 1));
        }

        Assert.That(cover.Depth(Vector2i.Zero), Is.EqualTo(8));
        cover.Snowfall = 60;
        Assert.That(cover.Depth(tile), Is.EqualTo(8));
    }

    [Test]
    public void OldPartialTrafficDoesNotCountTowardNewPath()
    {
        var cover = new WinterSnowComponent { Snowfall = 30 };
        for (var i = 0; i < 3; i++)
            cover.Cross(Vector2i.Zero);
        cover.Snowfall += 5;
        cover.Cross(Vector2i.Zero);
        Assert.That(cover.Depth(Vector2i.Zero), Is.EqualTo(8));
    }
}
