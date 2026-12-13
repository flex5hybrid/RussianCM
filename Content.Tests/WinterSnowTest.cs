using System.Collections.Generic;
using Content.Shared._RMC14.Weather;
using NUnit.Framework;
using Robust.Shared.Maths;

namespace Content.Tests;

[TestFixture]
public sealed class WinterSnowTest
{
    [Test]
    public void EveryLayerSlowsMovementAndOnlyTheLastBlocksIt()
    {
        Assert.That(SnowLayers.Speed(0), Is.EqualTo(1f));
        for (var depth = 1; depth <= SnowLayers.Maximum; depth++)
        {
            Assert.That(SnowLayers.Speed(depth), Is.LessThan(SnowLayers.Speed(depth - 1)));
            Assert.That(SnowLayers.Speed(depth) == 0f, Is.EqualTo(depth == 8));
        }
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
        cover.Snowfall++;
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
            heights.Add(SnowLayers.Depth(tile, 5, null));
            var previous = 0;
            for (var pulse = 0; pulse <= 20; pulse++)
            {
                var depth = SnowLayers.Depth(tile, 50 + pulse, 50);
                Assert.That(depth, Is.InRange(previous, previous + 1));
                previous = depth;
            }

            Assert.That(previous, Is.EqualTo(8));
            Assert.That(SnowLayers.Depth(tile, 70, null), Is.EqualTo(previous));
        }
        Assert.That(heights.Count, Is.GreaterThan(1));
    }
}
