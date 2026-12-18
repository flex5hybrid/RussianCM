using Content.IntegrationTests.Fixtures;
using Content.Shared._RMC14.NightVision;
using Content.Shared._RMC14.Visor;
using Content.Shared.PowerCell.Components;
using Robust.Server.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.Clothing;

public sealed class LegacyVisorTest : GameTest
{
    [Test]
    public async Task LegacyShellCanActivateWithoutNightVisionOrPower()
    {
        await Server.WaitAssertion(() =>
        {
            var shell = SEntMan.Spawn("RuMCLegacyNightVisionShell");
            var helmet = SEntMan.Spawn();
            try
            {
                var mount = SEntMan.AddComponent<CycleableVisorComponent>(helmet);
                var activate = new ActivateVisorEvent((helmet, mount), null);
                SEntMan.EventBus.RaiseLocalEvent(shell, ref activate);

                Assert.That(activate.Handled, Is.True);
                Assert.That(SEntMan.HasComponent<NightVisionVisorComponent>(shell), Is.False);
                Assert.That(SEntMan.HasComponent<NightVisionVisorComponent>(helmet), Is.False);
                Assert.That(SEntMan.HasComponent<PowerCellSlotComponent>(shell), Is.False);
                Assert.That(SEntMan.HasComponent<PointLightComponent>(helmet), Is.False);
            }
            finally
            {
                SEntMan.DeleteEntity(helmet);
                SEntMan.DeleteEntity(shell);
            }
        });
    }
}
