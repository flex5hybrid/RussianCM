using System.Linq;
using Content.Server._RuMC14.Maps;

namespace Content.IntegrationTests._RuMC14.Maps;

[TestFixture]
public sealed class MapRotationTest
{
    [Test]
    public void AMapReturnsAfterTwoOtherCompletedRounds()
    {
        string[] maps = ["A", "B", "C"];
        Assert.That(RuMCMapRotationSystem.Filter(maps, map => map, [["A"]], 2), Is.EqualTo(new[] { "B", "C" }));
        Assert.That(RuMCMapRotationSystem.Filter(maps, map => map, [["A"], ["B"]], 2), Is.EqualTo(new[] { "C" }));
        Assert.That(RuMCMapRotationSystem.Filter(maps, map => map, [["A"], ["B"], ["C"]], 2), Is.EqualTo(new[] { "A" }));
    }

    [Test]
    public void TooFewCandidatesReleasesOldestFirst()
    {
        string[] maps = ["A", "B"];
        var history = new[] { new[] { "A" }, new[] { "B" } };
        Assert.That(RuMCMapRotationSystem.Filter(maps, map => map, history, 2), Is.EqualTo(new[] { "A" }));
        Assert.That(RuMCMapRotationSystem.Filter(maps.TakeLast(1).ToArray(), map => map, history, 2), Is.EqualTo(new[] { "B" }));
        Assert.That(RuMCMapRotationSystem.Filter(maps, map => map, history, 0), Is.EqualTo(maps));
    }
}
