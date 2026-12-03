using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.Vehicle;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Vehicle;

[TestFixture]
public sealed class CMUTankTurretOffsetTest : GameTest
{
    private static readonly EntProtoId RotaryTurret = "VehicleSPPTankP17702";

    [Test]
    public async Task RotaryTurretUsesWestOffsetAtBothSectorBoundaries()
    {
        await Server.WaitAssertion(() =>
        {
            var prototype = SProtoMan.Index(RotaryTurret);
            Assert.That(prototype.TryComp<VehicleTurretComponent>(out var turret, SEntMan.ComponentFactory), Is.True);
            var system = Server.System<VehicleTurretSystem>();
            foreach (var degrees in new[] { 247.5, 292.5, -112.5, -67.5 })
            {
                var facing = Angle.FromDegrees(degrees);
                Assert.That(VehicleTurretDirectionHelpers.GetRenderAlignedCardinalDir(facing), Is.EqualTo(Direction.West));
                Assert.That(system.GetPixelOffset(turret!, facing), Is.EqualTo(turret!.PixelOffset + turret.PixelOffsetWest));
            }
        });
    }
}
