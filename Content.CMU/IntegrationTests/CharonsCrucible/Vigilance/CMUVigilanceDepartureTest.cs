using System;
using System.Numerics;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.CharonsCrucible.Vigilance;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.CharonsCrucible.Vigilance;

[TestFixture]
public sealed class CMUVigilanceDepartureTest : GameTest
{
    [Test]
    public async Task OnlyTheSameOperatorCanConfirmAnOpenOrder()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var console = SSpawnAtPosition("CMUComputerVigilanceNavigation", map.GridCoords);
            var state = SComp<CMUVigilanceDepartureConsoleComponent>(console);
            var operatorPos = map.GridCoords.Offset(new Vector2(0.5f, 0));
            var first = SSpawnAtPosition("CMMobHuman", operatorPos);
            var second = SSpawnAtPosition("CMMobHuman", operatorPos);
            var ui = Server.System<SharedUserInterfaceSystem>();
            const CMUVigilanceNavigationUiKey key = CMUVigilanceNavigationUiKey.Key;

            void Press(EntityUid user, bool confirm)
            {
                var message = new CMUVigilanceEngageFtlBuiMsg(confirm) { Actor = user, UiKey = key };
                SEntMan.EventBus.RaiseLocalEvent(console, ref message);
            }

            Press(first, false);
            Assert.That(state.ArmedBy, Is.Null);
            ui.OpenUi(console, key, first);
            Press(first, true);
            Assert.That(state.Departed, Is.False);
            Press(first, false);
            Assert.That(state.ArmedBy, Is.EqualTo(first));
            ui.OpenUi(console, key, second);
            Press(second, true);
            Assert.That(state.Departed, Is.False);
            ui.CloseUi(console, key, first);
            Assert.That(state.ArmedBy, Is.Null);

            Press(second, false);
            Assert.That(state.ArmedBy, Is.EqualTo(second));
            state.ConfirmUntil = TimeSpan.Zero;
            Press(second, true);
            Assert.That(state.Departed, Is.False);
            Press(second, false);
            Press(second, true);
            Assert.That(state.Departed, Is.True);
            Assert.That(state.TravelAt, Is.Not.Null);
        });
    }
}
