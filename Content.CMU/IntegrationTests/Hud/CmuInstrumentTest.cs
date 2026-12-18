using System.Linq;
using System.Numerics;
using Content.Client.CMU14.CorporateWork;
using Content.Client.CMU14.Fob;
using Content.Client.CMU14.Interface.Hud;
using Content.Client.CMU14.Medical.Treatment.Surgery;
using Content.Client.UserInterface.Screens;
using Content.Client.UserInterface.Systems.Atmos.GasTank;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Client.Wires.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CCVar;
using Content.Shared.CMU14.CorporateWork;
using Content.Shared.CMU14.Fob;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Hud;

[TestFixture, NonParallelizable]
public sealed class CmuInstrumentTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task SwitchOperatesOnLiveWindowsWithoutDuplicatingTheirSurface()
    {
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var frame = ui.GetType().GetMethod("FrameUpdate")!.CreateDelegate<Action<FrameEventArgs>>(ui);
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            var crt = cfg.GetCVar(CCVars.CrtUiEnabled);
            cfg.SetCVar(CCVars.CrtUiEnabled, true);
            ui.LoadScreen<DefaultGameScreen>();
            var key = new CmuWindowSwitch();
            ui.StateRoot.AddChild(key);
            var logistics = new CMULogisticsTerminalWindow();
            var station = new CMUFobControlWindow();
            void Settle()
            {
                for (var i = 0; i < 4; i++)
                    frame(new FrameEventArgs(1f / 60));
            }
            try
            {
                station.UpdateState(new CMUFobControlState(CMUFobReserveState.Starting, 80, 0, 10, 5,
                    20, 30, "A", "B", [new(CMUFobGunCondition.Engaging, 4, 2)], false, true));
                station.OpenCentered();
                logistics.OpenCentered();
                Settle();
                Assert.That(station.Activate.Disabled, Is.True);
                Assert.That(station.Deactivate.Disabled, Is.False);
                Assert.That(CmuInstrument.For(station).Code, Is.EqualTo("TAC"));
                Assert.That(CmuInstrument.For(logistics).Code, Is.EqualTo("LOG"));
                var size = station.Size;
                var original = station.Children.OfType<CmuCrtWindowSurface>().Single();
                var trim = original.Children.OfType<CmuInstrumentTrim>().Single();
                Assert.That(trim.MouseFilter, Is.EqualTo(Control.MouseFilterMode.Ignore));
                Assert.That(key.Disabled, Is.False);
                key.ShowList();
                Settle();
                Assert.That(key.List?.Parent, Is.SameAs(ui.ModalRoot));
                key.Select(station, CmuWindowSwitch.Dock.Left);
                Settle();
                Assert.That(key.List, Is.Null);
                Assert.That(station.IsAtFront(), Is.True);
                Assert.That(station.Position.X, Is.LessThanOrEqualTo(8));
                key.Select(station, CmuWindowSwitch.Dock.Right);
                Settle();
                Assert.That(station.Position.X + station.Width, Is.GreaterThanOrEqualTo(ui.WindowRoot.Width - 9));
                key.Select(station, CmuWindowSwitch.Dock.Center);
                Settle();
                Assert.That(station.Size, Is.EqualTo(size));
                Assert.That(station.Position.X, Is.EqualTo(MathF.Max(0, (ui.WindowRoot.Width - size.X) / 2)).Within(1));
                key.ShowList();
                station.Close();
                Settle();
                Assert.That(key.List, Is.Null);
                key.Select(station, CmuWindowSwitch.Dock.Center);
                Assert.That(station.IsOpen, Is.False);
                station.OpenCentered();
                Settle();
                Assert.That(station.Children.OfType<CmuCrtWindowSurface>().Single(), Is.SameAs(original));
                Assert.That(original.Children.OfType<CmuInstrumentTrim>().Single(), Is.SameAs(trim));
                Assert.That(logistics.IsOpen, Is.True);
                key.ShowList();
                key.Orphan();
                Assert.That(key.List, Is.Null);
            }
            finally
            {
                key.Orphan();
                logistics.Close();
                station.Close();
                ui.UnloadScreen();
                cfg.SetCVar(CCVars.CrtUiEnabled, crt);
            }
        });
    }

    [Test]
    public async Task ServicePanelsKeepNativeChildrenAndChatCaptionReceivesInput()
    {
        await Client.WaitAssertion(() =>
        {
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var frame = ui.GetType().GetMethod("FrameUpdate")!.CreateDelegate<Action<FrameEventArgs>>(ui);
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            var crt = cfg.GetCVar(CCVars.CrtUiEnabled);
            var legacy = cfg.GetCVar(CCVars.ChatLegacyMode);
            cfg.SetCVar(CCVars.CrtUiEnabled, true);
            cfg.SetCVar(CCVars.ChatLegacyMode, false);
            using var host = new LayoutContainer { SetSize = new Vector2(340, 350) };
            var chat = new ResizableChatBox();
            chat.EnableHudWorkspace();
            host.AddChild(chat);
            LayoutContainer.SetAnchorPreset(chat, LayoutContainer.LayoutPreset.Wide);
            var gas = new GasTankWindow();
            var wires = new WiresMenu();
            var gasRoot = gas.GetChild(0);
            var wireRoot = wires.GetChild(0);
            gas.OpenCentered();
            wires.OpenCentered();
            ui.WindowRoot.AddChild(host);
            try
            {
                for (var i = 0; i < 12; i++)
                {
                    frame(new FrameEventArgs(1f / 60));
                    host.Measure(host.SetSize);
                    host.Arrange(UIBox2.FromDimensions(Vector2.Zero, host.SetSize));
                }
                Assert.That(gasRoot.Parent, Is.SameAs(gas));
                Assert.That(wireRoot.Parent, Is.SameAs(wires));
                Assert.That(gas.Children.OfType<CmuInstrumentTrim>().Single().Instrument.Code, Is.EqualTo("ENG"));
                Assert.That(wires.Children.OfType<CmuInstrumentTrim>().Single().Instrument.Code, Is.EqualTo("ENG"));
                var key = Descendants(chat).OfType<CmuWindowSwitch>().Single();
                var point = new ScreenCoordinates(key.GlobalPixelPosition + key.PixelSize / 2, key.Root!.Window!.Id);
                Assert.That(ui.MouseGetControl(point), Is.SameAs(key));
                var pos = gas.Position;
                key.ShowList();
                Assert.That(key.List, Is.Not.Null);
                key.Select(gas, CmuWindowSwitch.Dock.Right);
                Assert.That(gas.Position, Is.EqualTo(pos));
                Assert.That(gas.IsAtFront(), Is.True);
            }
            finally
            {
                host.Orphan();
                gas.Close();
                wires.Close();
                cfg.SetCVar(CCVars.CrtUiEnabled, crt);
                cfg.SetCVar(CCVars.ChatLegacyMode, legacy);
            }
        });

        static IEnumerable<Control> Descendants(Control control)
        {
            foreach (var child in control.Children)
            {
                yield return child;
                foreach (var grandchild in Descendants(child))
                    yield return grandchild;
            }
        }
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CargoReadoutsTrackPicksThroughRefreshAndNeverChangeSubmission(bool enabled)
    {
        await Client.WaitAssertion(() =>
        {
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            var crt = cfg.GetCVar(CCVars.CrtUiEnabled);
            cfg.SetCVar(CCVars.CrtUiEnabled, enabled);
            try
            {
                var station = new CMULogisticsTerminalWindow();
                var state = new CMULogisticsTerminalBuiState([new("cmu-logistics-tier-light", 2, 75)], 0,
                    [new("cmu-logistics-cargo-1", 4, 0, 40), new("cmu-logistics-cargo-2", 3, 2, 85)],
                    4, 0, TimeSpan.Zero, null);
                station.UpdateState(state);
                Assert.That(station.Limits.Visible, Is.EqualTo(enabled));
                Assert.That(station.SubmitButton.Disabled, Is.True);
                ((Button) station.CrateRows.GetChild(0)).Pressed = true;
                station.UpdateState(state);
                Assert.That(station.SubmitButton.Disabled, Is.False);
                Assert.That(station.MassGauge.Fill, Is.EqualTo(1));
                Assert.That(station.MassGauge.Over, Is.False);
                Assert.That(station.RiskGauge.Fill, Is.Zero);
                ((Button) station.CrateRows.GetChild(1)).Pressed = true;
                station.UpdateState(state);
                Assert.That(station.MassGauge.Over && station.RiskGauge.Over, Is.True);
                Assert.That(station.RiskGauge.Fill, Is.EqualTo(1));
                Assert.That(station.SubmitButton.Disabled, Is.True);
                station.UpdateState(new CMULogisticsTerminalBuiState([], null, [], 0, 0, TimeSpan.Zero, null));
                Assert.That(station.Limits.Visible, Is.False);
                Assert.That(station.SubmitButton.Disabled, Is.True);
                var surgery = new CMUSurgeryWindow();
                Assert.That(CmuInstrument.For(surgery).Code, Is.EqualTo("MED"));
            }
            finally
            {
                cfg.SetCVar(CCVars.CrtUiEnabled, crt);
            }
        });
    }
}
