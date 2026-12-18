using Content.Client.CMU14.Lobby;
using Content.Client.Gameplay;
using Content.Client.Launcher;
using Content.Client.MainMenu;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.MainMenu.UI;
using Content.Client.Parallax;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Robust.Client.ResourceManagement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Network;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuTransitConnectionTest
{
    [Test]
    public void ALongLoadCannotSkipTheFirstVisibleFrames()
    {
        var clock = new CmuTransitClock();
        var first = TimeSpan.FromMinutes(1);
        Assert.That(clock.Present(first), Is.Zero);
        var afterStall = clock.Present(first + TimeSpan.FromSeconds(8));
        Assert.That(afterStall, Is.GreaterThan(0).And.LessThan(0.1f));
        Assert.That(clock.Present(first + TimeSpan.FromSeconds(8)), Is.EqualTo(afterStall));
        for (var i = 1; i <= 160; i++)
            clock.Present(first + TimeSpan.FromSeconds(8) + TimeSpan.FromMilliseconds(i * 20));
        Assert.That(clock.Age, Is.GreaterThan(3f));
    }

    [TestCase(typeof(LauncherConnecting))]
    [TestCase(typeof(MainScreen))]
    public void ReconnectingToTheRoundDoesNotRequireAPreviousLobby(Type connection)
    {
        Assert.That(CmuLobbyDeploymentUIController.Route(connection, typeof(GameplayState)),
            Is.EqualTo(CmuTransitPass.Rejoin));
        Assert.That(CmuLobbyDeploymentUIController.Route(typeof(GameplayState), connection),
            Is.EqualTo(CmuTransitPass.Disconnect));
        Assert.That(CmuLobbyDeploymentUIController.Route(typeof(LobbyState), connection),
            Is.EqualTo(CmuTransitPass.Disconnect));
        Assert.That(CmuLobbyDeploymentUIController.Route(connection, typeof(LobbyState)), Is.Null,
            "The cold boot must own this transition without a second overlay.");
    }

    [TestCase(ClientConnectionState.NotConnecting, -1, false)]
    [TestCase(ClientConnectionState.ResolvingHost, 0, true)]
    [TestCase(ClientConnectionState.EstablishingConnection, 1, true)]
    [TestCase(ClientConnectionState.Handshake, 2, true)]
    [TestCase(ClientConnectionState.Connected, 3, false)]
    public void MeterAndCancellationUseTheActualConnectionState(ClientConnectionState state, int stage, bool cancel)
    {
        Assert.That(CmuTransitMeter.Step(state), Is.EqualTo(stage));
        Assert.That(CmuTransitConsole.CanCancel(state), Is.EqualTo(cancel));
    }

    [TestCase("ss14://host.invalid:1212/route?session=1#extra", "host.invalid:1212")]
    [TestCase("udp://127.0.0.1:1234", "127.0.0.1:1234")]
    [TestCase("[::1]:1212", "[::1]:1212")]
    [TestCase("ss14://user@host.invalid?token=test", "host.invalid")]
    [TestCase("not an address", "")]
    public void ConnectionPanelShowsOnlyTheEndpoint(string input, string expected)
    {
        Assert.That(LauncherConnectingGui.DisplayAddress(input), Is.EqualTo(expected));
    }
}

[TestFixture, NonParallelizable]
public sealed class CmuTransitTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task DirectConnectionRecoveryKeepsTheInputFieldsAndTheClassicFallback()
    {
        await Client.WaitAssertion(() =>
        {
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var terminal = cfg.GetCVar(CCVars.CMULobbyTerminal);
            var reduced = cfg.GetCVar(CCVars.ReducedMotion);
            var menu = new MainMenuControl(Client.ResolveDependency<IResourceCache>(), cfg);
            ui.StateRoot.AddChild(menu);
            try
            {
                menu.AddressBox.Text = "host.invalid:1212";
                menu.UsernameBox.Text = "Example";
                menu.ShowConnecting(true);
                menu.LinkChanged(ClientConnectionState.Handshake);
                Assert.That(menu.CancelConnect.Visible, Is.True);
                Assert.That(menu.DirectConnectButton.Visible, Is.False);

                menu.ShowConnecting(false);
                menu.ShowCancelled();
                Assert.That(menu.DirectConnectButton.Visible, Is.True);
                Assert.That(menu.CancelConnect.Visible, Is.False);
                Assert.That(menu.FindControl<Button>("CopyReason").Visible, Is.False);

                menu.ShowFailure("Test failure");
                // A scroll area reports zero height by default. A visible copy button
                // alone must not pass when the disconnect reason is unreadable.
                var reason = menu.FindControl<ScrollContainer>("Failure");
                reason.Measure(new System.Numerics.Vector2(460, 250));
                Assert.That(reason.DesiredSize.Y, Is.GreaterThan(0));
                Assert.That(menu.FindControl<Button>("CopyReason").Visible, Is.True);
                menu.ShowConnecting(true);
                Assert.That(menu.FindControl<Button>("CopyReason").Visible, Is.False);
                Assert.That(menu.AddressBox.Text, Is.EqualTo("host.invalid:1212"));
                Assert.That(menu.UsernameBox.Text, Is.EqualTo("Example"));

                cfg.SetCVar(CCVars.CMULobbyTerminal, false);
                cfg.SetCVar(CCVars.ReducedMotion, true);
                var backdrop = menu.FindControl<ParallaxControl>("BackgroundParallax");
                Assert.That(backdrop.Visible, Is.True);
                Assert.That(backdrop.SpeedX, Is.Zero);
                Assert.That(backdrop.SpeedY, Is.Zero);
                Assert.That(menu.FindControl<CmuDesktopGlass>("TransitGlass").Visible, Is.False);
            }
            finally
            {
                menu.Orphan();
                cfg.SetCVar(CCVars.CMULobbyTerminal, terminal);
                cfg.SetCVar(CCVars.ReducedMotion, reduced);
            }
        });
    }

    [Test]
    public async Task IdentityUsesOnlyTheSelectedRecordAndCanBeSkipped()
    {
        await Client.WaitAssertion(() =>
        {
            var lobby = (LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
            var prefs = Client.ResolveDependency<IClientPreferencesManager>();
            var boot = lobby.FindControl<CmuDesktopBoot>("DesktopBoot");
            var characters = new Dictionary<int, HumanoidCharacterProfile>
            {
                [0] = new() { Name = "Hidden Record" },
                [3] = new() { Name = "Алёна\nВетрова" },
            };
            Assert.That(LobbyGui.TransitIdentity(null), Is.Null);
            Assert.That(LobbyGui.TransitIdentity(new PlayerPreferences(characters, 1, default, [])), Is.Null);
            var text = LobbyGui.TransitIdentity(new PlayerPreferences(characters, 3, default, []));
            Assert.That(text, Does.Contain("0004"));
            Assert.That(text, Does.Contain("Алёна Ветрова"));
            Assert.That(text, Does.Not.Contain("Hidden"));

            var focus = Client.ResolveDependency<IUserInterfaceManager>().KeyboardFocused;
            boot.Begin(prefs);
            boot.Begin(prefs);
            Assert.That(boot.Active, Is.True);
            Assert.That(boot.MouseFilter, Is.EqualTo(Control.MouseFilterMode.Ignore));
            boot.Skip();
            Assert.That(boot.Visible, Is.False);
            Assert.That(Client.ResolveDependency<IUserInterfaceManager>().KeyboardFocused, Is.SameAs(focus));
        });
    }

    [Test]
    public async Task ClassicReducedMotionAndZeroSignalPreventDeployment()
    {
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var lobby = (LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
        var terminal = cfg.GetCVar(CCVars.CMULobbyTerminal);
        var motion = cfg.GetCVar(CCVars.ReducedMotion);
        var signal = cfg.GetCVar(CCVars.CMULobbySignal);
        try
        {
            await Client.WaitAssertion(() =>
            {
                cfg.SetCVar(CCVars.CMULobbyTerminal, false);
                cfg.SetCVar(CCVars.ReducedMotion, false);
                cfg.SetCVar(CCVars.CMULobbySignal, 100);
                Assert.That(lobby.DeploymentStrength(), Is.Zero);
                cfg.SetCVar(CCVars.CMULobbyTerminal, true);
                cfg.SetCVar(CCVars.ReducedMotion, true);
                Assert.That(lobby.DeploymentStrength(), Is.Zero);
                cfg.SetCVar(CCVars.ReducedMotion, false);
                cfg.SetCVar(CCVars.CMULobbySignal, 0);
                Assert.That(lobby.DeploymentStrength(), Is.Zero);
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                cfg.SetCVar(CCVars.CMULobbyTerminal, terminal);
                cfg.SetCVar(CCVars.ReducedMotion, motion);
                cfg.SetCVar(CCVars.CMULobbySignal, signal);
            });
        }
    }
}
