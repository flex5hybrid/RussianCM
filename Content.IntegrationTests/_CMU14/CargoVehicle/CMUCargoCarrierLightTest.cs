using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.CargoVehicle;

/// <summary>
///     The Bison remote cargo carrier has an always-on front PointLight, matching the paddy-wagon radius.
/// </summary>
[TestFixture]
public sealed class CMUCargoCarrierLightTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = false, Dirty = true };

    [Test]
    public async Task CarrierHasAlwaysOnFrontPointLight()
    {
        await Server.WaitAssertion(() =>
        {
            var carrier = SEntMan.SpawnEntity("CMUCargoCarrier", MapCoordinates.Nullspace);
            Assert.That(SEntMan.TryGetComponent(carrier, out PointLightComponent? light), Is.True,
                "CMUCargoCarrier should have a PointLight.");
            Assert.That(light!.Enabled, Is.True, "The carrier light should be on with no switch.");
            Assert.That(light.Radius, Is.EqualTo(6f).Within(0.01f));
            Assert.That(light.Energy, Is.EqualTo(1f).Within(0.01f));
            Assert.That(light.Color, Is.EqualTo(Color.White));
            // Local -Y is facing (Angle.Zero is south). The offset is rotated with the entity.
            Assert.That(light.Offset, Is.EqualTo(new Vector2(0f, -0.85f)));
            Assert.That(light.MaskAutoRotate, Is.False);
            Assert.That(light.LightMask, Is.Null);
            Assert.That(light.NetSyncEnabled, Is.True);
        });
    }
}
