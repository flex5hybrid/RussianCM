using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.CMU14.ZLevels.Core;
using Content.Client.Viewport;
using Content.Shared.CMU14.ZLevels.Core;
using NUnit.Framework;
using Robust.Client.Graphics;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.Tests.CMU.ZLevels;

[TestFixture]
public sealed class CMUZRenderTest
{
    [Test]
    public void DefaultAndBalancedKeepMainViewportResolution()
    {
        Assert.That(CMUZGraphicsQuality.Default.Crowd, Is.Zero);
        Assert.That(CMUZGraphicsQuality.Balanced.Crowd, Is.Zero);
        Assert.That(CMUZGraphicsQuality.Default.Depth, Is.EqualTo(8));
        Assert.That(CMUZGraphicsQuality.Balanced.Depth, Is.EqualTo(3));
    }

    [Test]
    public void FinalFloorStaysSharpWhenLookUpHasNoUpperMap()
    {
        var eye = new ScalingViewport.ZEye { Depth = 0, BlurCurrentLevel = true, IsFinalPass = true };
        Assert.That(CMUZLevelBlurOverlay.ShouldBlurPass(eye), Is.False);
        eye.IsFinalPass = false;
        Assert.That(CMUZLevelBlurOverlay.ShouldBlurPass(eye), Is.True);
    }

    [TestCase(0, 1f)]
    [TestCase(28, 0.75f)]
    [TestCase(-90, 0.5f)]
    public void DeepCropKeepsTheParentPixelGrid(int degrees, float scale)
    {
        var size = new Vector2i(1921, 1081);
        var renderScale = new Vector2(2f);
        var eye = new Eye
        {
            Position = new MapCoordinates(12, -8, MapId.Nullspace),
            Offset = new Vector2(0.34f, -0.9f),
            Scale = new Vector2(1.2f, 0.95f),
            Rotation = Angle.FromDegrees(degrees),
        };
        var parent = CMUZRenderRegion.Full(size, scale);
        var opening = new Box2(353, 190, 421, 281);
        var deep = CMUZRenderRegion.FitDeep(parent.Target, opening, default);
        Assert.That(deep.Pixels * 2, Is.LessThanOrEqualTo(parent.Pixels));
        Assert.That(deep.Scale, Is.EqualTo(Vector2.One));
        Assert.That(new Box2(deep.Origin, deep.Origin + deep.Extent).Contains(opening.Enlarged(32f)));
        var pixels = renderScale * parent.Scale;
        var expected = ScalingViewport.ProjectViewportLocalToMap(opening.TopRight, parent.Target, pixels, eye);
        eye.Offset += deep.CameraShift(eye, pixels, parent.Target);
        var actual = ScalingViewport.ProjectViewportLocalToMap(opening.TopRight - deep.Origin, deep.Target, pixels, eye);
        Assert.That(Vector2.Distance(expected.Position, actual.Position), Is.LessThan(0.0001f));
        Assert.That(CMUZRenderRegion.FitDeep(parent.Target, new Box2(Vector2.Zero, parent.Target), deep.Extent).Target,
            Is.EqualTo(parent.Target));
    }

    [Test]
    public void SplitRequiresSeparatedPaddedTargetsAndSufficientSavings()
    {
        var size = new Vector2i(1920, 1080);
        var single = CMUZRenderRegion.Full(size, 0.75f);
        Box2[] holes = [new(48, 78, 80, 110), new(76, 130, 108, 162), new(1700, 810, 1732, 842)];
        Assert.That(CMUZRenderRegion.TrySplit(size, 0.75f, Matrix3x2.Identity, holes, 40, single,
            out var a, out var b), Is.True);
        Assert.That(a.Pixels + b.Pixels, Is.LessThan(single.Pixels / 2));
        Assert.That(a.Origin.X + a.Extent.X <= b.Origin.X || a.Origin.Y + a.Extent.Y <= b.Origin.Y);
        foreach (var hole in holes)
        {
            var padded = hole.Enlarged(40);
            Assert.That(new Box2(a.Origin, a.Origin + a.Extent).Contains(padded) ||
                new Box2(b.Origin, b.Origin + b.Extent).Contains(padded));
        }

        Assert.That(CMUZRenderRegion.TrySplit(size, 0.75f, Matrix3x2.Identity, holes[..2], 40, single,
            out _, out _), Is.False);
        Assert.That(CMUZRenderRegion.TrySplit(size, 0.75f, Matrix3x2.Identity,
            [new Box2(25, 22, 1875, 510), new Box2(25, 670, 1875, 1050)], 40, single,
            out _, out _), Is.False);
    }

    [TestCase(-1, 16, 17)]
    [TestCase(-2, 66, 67)]
    [TestCase(-3, 66, 67)]
    [TestCase(-8, 66, 67)]
    public void AdaptiveRefreshOnlyReusesWithinItsDeadline(int depth, int before, int after)
    {
        var moving = new ScalingViewport.CMUZSceneStamp(default, 1, 2, false);
        var scenery = moving with { Static = true };
        var age = TimeSpan.FromMilliseconds(before);
        Assert.That(moving.Fresh(depth, true, true, false, age));
        Assert.That(moving.Fresh(depth, true, true, false, TimeSpan.FromMilliseconds(after)), Is.False);
        Assert.That(moving.Fresh(depth, false, true, true, age), Is.False);
        Assert.That(scenery.Fresh(depth, false, true, false, age), Is.False);
        Assert.That(scenery.Fresh(depth, false, true, true, TimeSpan.FromMilliseconds(8)));
        Assert.That(scenery.Fresh(depth, false, false, true, age), Is.False);
        Assert.That(scenery.Fresh(depth, true, true, false, TimeSpan.FromMilliseconds(100)), Is.False);
        Assert.That(scenery.Fresh(depth, true, true, true, TimeSpan.FromMilliseconds(-1)), Is.False);
    }

    [Test]
    public void SolidRectangleMergesAcrossNegativeChunkSeamsBeforeApplyingBudget()
    {
        var runs = new CMUZLevelOpeningCache.OpeningRuns();
        var rectangles = new List<Box2>();
        var chunks = new List<ulong> { ulong.MaxValue, ulong.MaxValue, ulong.MaxValue };
        for (var y = -8; y <= 8; y += 8)
        {
            Assert.That(runs.Append(chunks, -8, y, -7, -6, 12, 13, 1,
                Matrix3x2.Identity, 2, rectangles), Is.True);
        }

        Assert.That(rectangles, Is.EqualTo(new[] { new Box2(-7, -6, 13, 14) }));
        runs.Reset();
        Assert.That(runs.Append(chunks, -8, 24, -7, 24, 12, 30, 1,
            Matrix3x2.Identity, 2, rectangles), Is.False, "Return a sentinel when the budget is exceeded");
        Assert.That(rectangles.Count, Is.EqualTo(2));
    }

    [Test]
    public void MergedCoverageMatchesEveryOriginalTileIncludingGapsAndDisconnectedIslands()
    {
        var random = new Random(17);
        var runs = new CMUZLevelOpeningCache.OpeningRuns();
        var boxes = new List<Box2>();
        for (var sample = 0; sample < 100; sample++)
        {
            runs.Reset();
            boxes.Clear();
            var tiles = new bool[24, 16];
            for (var row = 0; row < 2; row++)
            {
                var masks = new List<ulong> { 0, 0, 0 };
                for (var x = 0; x < 24; x++)
                for (var y = 0; y < 8; y++)
                {
                    if (random.Next(100) < sample)
                    {
                        masks[x / 8] |= 1UL << (8 * y + x % 8);
                        tiles[x, row * 8 + y] = true;
                    }
                }

                runs.Append(masks, -8, row * 8 - 8, -5, -6, 13, 5, 1, Matrix3x2.Identity, 513, boxes);
            }

            for (var x = -8; x < 16; x++)
            for (var y = -8; y < 8; y++)
            {
                var open = x is >= -5 and <= 13 && y is >= -6 and <= 5 && tiles[x + 8, y + 8];
                if (boxes.Count(box => box.Contains(new Vector2(x + 0.5f, y + 0.5f))) != (open ? 1 : 0))
                    Assert.Fail($"Wrong coverage in sample {sample} at ({x}, {y})");
            }
        }
    }

    [Test]
    public void RotatedGridRetainsPerTileBounds()
    {
        var boxes = new List<Box2>();
        var rotation = Matrix3x2.CreateRotation(0.4f);
        new CMUZLevelOpeningCache.OpeningRuns().Append(new List<ulong> { 0x0303 }, 0, 0,
            0, 0, 7, 7, 2f, rotation, 5, boxes);
        Assert.That(boxes, Has.Count.EqualTo(4));
        Assert.That(boxes[3], Is.EqualTo(rotation.TransformBox(new Box2(2, 2, 4, 4))));
    }

    [Test]
    public void OnlyOverlappingOpeningsReachTheNextLevel()
    {
        var mask = new CMUZVisibilityMask();
        var view = new Box2(0, 0, 30, 20);
        mask.SetOpenings(default, view, new[] { new Box2(0, 0, 1, 20), new Box2(1, 0, 30, 1) }, true);
        Assert.That(mask.WorthCulling(view), Is.True);
        Assert.That(mask.WorthCulling(new Box2(0, 0, 1, 10)), Is.False);
        Assert.That(mask.WorthTestingCandidates(3), Is.False);
        Assert.That(mask.WorthTestingCandidates(300), Is.True);
        var deeper = new[] { new Box2(4, 4, 8, 8) };
        Assert.That(mask.IntersectOpenings(deeper, false, 512), Is.False);
        Assert.That(mask.Bounds, Has.Count.EqualTo(2));
        Assert.That(mask.IntersectOpenings(deeper, true, 512), Is.True);
        Assert.That(mask.Visibility, Is.EqualTo(CMUZVisibility.Hidden));

        mask.SetOpenings(default, view, deeper, false);
        Assert.That(mask.WorthCulling(view), Is.False);
        Assert.That(mask.CoversWorldBounds, Is.True);
        mask.SetOpenings(default, view, deeper, true, dynamicOnly: false);
        Assert.That(mask.WorthTestingCandidates(1), Is.True);
        mask.SetOpenings(default, view, Enumerable.Repeat(deeper[0], 65).ToArray(), true);
        Assert.That(mask.WorthCulling(view), Is.False);
    }

    [TestCase(0, 1f)]
    [TestCase(28, 0.75f)]
    [TestCase(-90, 0.5f)]
    [TestCase(175, 0.75f)]
    public void CroppedSecondaryViewMapsBackToTheSameWorldPixels(int degrees, float scale)
    {
        var size = new Vector2i(1921, 1081);
        var renderScale = new Vector2(2, 2);
        var eye = new Eye
        {
            Position = new MapCoordinates(12, -8, MapId.Nullspace),
            Offset = new Vector2(0.34f, -0.9f),
            Scale = new Vector2(1.2f, 0.95f),
            Rotation = Angle.FromDegrees(degrees),
        };
        eye.GetViewMatrix(out var matrix, renderScale * new Vector2(1, -1) * EyeManager.PixelsPerMeter);
        matrix.Translation += size / 2f;
        var center = ScalingViewport.ProjectViewportLocalToMap(new Vector2(403, 826), size, renderScale, eye).Position;
        var aperture = Box2.CenteredAround(center, new Vector2(1.1f, 2.3f));
        var region = CMUZRenderRegion.Fit(size, scale, matrix, new[] { aperture }, 40, default);
        Assert.That(region.Pixels, Is.LessThan((long) size.X * size.Y / 8));
        var destination = region.Destination(UIBox2.FromDimensions(new Vector2(13, 22), size / 2f), size);
        var offset = eye.Offset;
        var shift = region.CameraShift(eye, renderScale, size);
        foreach (var corner in new[] { aperture.BottomLeft, aperture.TopRight, aperture.TopLeft, aperture.BottomRight })
        {
            var screen = Vector2.Transform(corner, matrix);
            var relative = screen - region.Origin;
            Assert.That(relative.X, Is.InRange(39.99f, region.Extent.X - 39.99f));
            Assert.That(relative.Y, Is.InRange(39.99f, region.Extent.Y - 39.99f));
            var texel = relative * region.Scale;
            eye.Offset = offset + shift;
            var actual = ScalingViewport.ProjectViewportLocalToMap(texel, region.Target, renderScale * region.Scale, eye);
            Assert.That(Vector2.Distance(actual.Position, corner), Is.LessThan(0.0001f));
            var composite = destination.TopLeft + texel / region.Target * destination.Size;
            Assert.That(Vector2.Distance(composite, new Vector2(13, 22) + screen / 2), Is.LessThan(0.001f));
        }
    }

    [Test]
    public void SecondaryTargetsKeepSizeDuringPansAndFallBackForLargeOrUnknownViews()
    {
        var size = new Vector2i(1920, 1080);
        var full = CMUZRenderRegion.Full(size, 0.75f);
        Assert.That(full.Target, Is.EqualTo(new Vector2i(1440, 810)));
        Assert.That(CMUZRenderRegion.Full(size, float.NaN).Target, Is.EqualTo(size));
        Assert.That(CMUZRenderRegion.Fit(size, 0.75f, Matrix3x2.Identity,
            Array.Empty<Box2>(), 32, default), Is.EqualTo(full));
        Assert.That(CMUZRenderRegion.Fit(size, 0.75f, Matrix3x2.Identity,
            new[] { new Box2(0, 0, 1, 1), new Box2(1918, 1078, 1919, 1079) }, 32, default), Is.EqualTo(full));

        var last = Vector2i.Zero;
        for (var i = 0; i <= 1888; i++)
        {
            var region = CMUZRenderRegion.Fit(size, 0.75f, Matrix3x2.Identity,
                new[] { new Box2(i, 500, i + 32, 532) }, 38, last);
            Assert.That(region.Target, Is.EqualTo(new Vector2i(96, 96)));
            Assert.That(region.Origin.X, Is.InRange(0, 1792));
            last = region.Extent;
        }
    }

    [Test]
    public void StairBroadPhaseNeverRejectsAnAdmittedPoint()
    {
        var view = new Box2(-10, -9, 10, 9);
        var offset = new Vector2(0.75f, -0.62f);
        var stair = new Vector2(0.12f, 0.23f);
        for (var degrees = 0; degrees < 360; degrees += 5)
        {
            var viewer = stair - Angle.FromDegrees(degrees).ToWorldVec() * 2f;
            var found = CMUZLevelStairPreviewVisibility.TrySearchBounds(viewer, stair, offset, view, out var search);
            for (var x = -10; x <= 10; x++)
            for (var y = -9; y <= 9; y++)
            {
                var p = new Vector2(x, y);
                if (CMUZLevelStairPreviewVisibility.IsInFrontOfStair(viewer, stair, p - offset) &&
                    (!found || !search.Contains(p)))
                    Assert.Fail($"Missing {p} facing {degrees} degrees");
            }
        }

        Assert.That(CMUZLevelStairPreviewVisibility.TrySearchBounds(stair, stair, offset, view, out var all), Is.True);
        Assert.That(all, Is.EqualTo(view));
        Assert.That(CMUZLevelStairPreviewVisibility.TrySearchBounds(stair - Vector2.UnitX, stair,
            offset, view, out var front), Is.True);
        Assert.That(front.Width, Is.LessThan(view.Width / 2));
    }
}
