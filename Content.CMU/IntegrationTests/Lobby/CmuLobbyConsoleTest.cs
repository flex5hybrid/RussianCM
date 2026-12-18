using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.CMU14.Lobby;
using Content.Client.GameTicking.Managers;
using Content.Client.Info;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Stylesheets;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuLobbyConsoleTestData
{
    [Test]
    public void ReadingOneApplicationLeavesOtherNotificationsPending()
    {
        var journal = new CmuLobbyJournal();
        var chart = journal.Record("NAV", "map", "surface", true);
        var log = journal.Record("NET", "link", "comms", false);
        var mode = journal.Record("OPS", "mode", "intel", true);
        var crew = journal.Record("CREW", "ready", "intel", true);

        Assert.That(journal.Items, Is.EqualTo(new[] { crew, mode, log, chart }));
        Assert.That(journal.Unread, Is.EqualTo(3));
        journal.Read("intel");
        Assert.That(journal.Unread, Is.EqualTo(1));
        Assert.That(chart.Unread, Is.True);
        Assert.That(crew.Unread || mode.Unread || log.Unread, Is.False);

        journal.Read();
        Assert.That(journal.Unread, Is.Zero);
        Assert.That(journal.Items, Has.Count.EqualTo(4), "Reading does not delete the history.");
    }

    [Test]
    public void EvictionDropsUnreadStateAndResetStartsAnEmptySession()
    {
        var journal = new CmuLobbyJournal();
        journal.Record("NAV", "oldest", "surface", true);
        for (var i = 1; i < CmuLobbyJournal.Capacity; i++)
            journal.Record("NET", i.ToString(), "comms", false);

        Assert.That(journal.Unread, Is.EqualTo(1));
        var newest = journal.Record("COM", "latest", "comms", false);
        Assert.That(journal.Items, Has.Count.EqualTo(CmuLobbyJournal.Capacity));
        Assert.That(journal.Items[0], Is.SameAs(newest));
        Assert.That(journal.Unread, Is.Zero);
        journal.Record("OPS", "started", "intel", true);
        journal.Reset();
        Assert.That(journal.Items, Is.Empty);
        Assert.That(journal.Unread, Is.Zero);
    }

    [Test]
    public void CompletionUsesOnlyAvailableFloorsAndDeduplicatesProgramAliases()
    {
        string[] programs = ["manifest", "map", "map", "intel"];
        int[] floors = [-2, 0, 3, 3];
        var options = CmuDeskCommands.Complete("  MA", programs, floors);
        Assert.That(options, Is.EqualTo(new[] { "manifest", "map", "map z+3", "map z-2", "map z0" }));
        Assert.That(CmuDeskCommands.Complete("map z-", programs, floors), Is.EqualTo(new[] { "map z-2" }));
        Assert.That(CmuDeskCommands.Complete("map z", programs, []), Is.Empty);
        Assert.That(CmuDeskCommands.Complete("unsupported", programs, floors), Is.Empty);
        foreach (var command in CmuDeskCommands.Complete("map z", programs, floors))
        {
            Assert.That(CmuDeskCommands.TryLevel(command, out var level), Is.True);
            Assert.That(floors, Does.Contain(level));
        }
    }

    [TestCase("map z-4", -4)]
    [TestCase("map z+12", 12)]
    [TestCase("map z0", 0)]
    public void SignedFloorsAreParsedWithoutChangingTheirDirection(string command, int expected)
    {
        Assert.That(CmuDeskCommands.TryLevel(command, out var level), Is.True);
        Assert.That(level, Is.EqualTo(expected));
    }

    [TestCase("map")]
    [TestCase("map z")]
    [TestCase("map z+")]
    [TestCase("map z-1 extra")]
    [TestCase("map z1.5")]
    [TestCase("map z2147483648")]
    [TestCase("status z0")]
    public void InvalidLevelCommandsCannotSilentlySelectGround(string command)
    {
        Assert.That(CmuDeskCommands.TryLevel(command, out _), Is.False);
    }
}

[TestFixture, NonParallelizable]
public sealed class CmuLobbyConsoleTest : GameTest
{
    // The cached screen and desktop history live on the client beyond a single test.
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    private async Task WithConsole(Func<LobbyGui, Task> test)
    {
        var config = Client.ResolveDependency<IConfigurationManager>();
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        var terminal = config.GetCVar(CCVars.CMULobbyTerminal);
        var crt = config.GetCVar(CCVars.CrtUiEnabled);
        var signal = config.GetCVar(CCVars.CMULobbySignal);
        var motion = config.GetCVar(CCVars.ReducedMotion);
        var sound = config.GetCVar(CCVars.CMULobbyKeyTones);
        try
        {
            await Client.WaitPost(() =>
            {
                config.SetCVar(CCVars.CMULobbyKeyTones, false);
                config.SetCVar(CCVars.ReducedMotion, true);
                config.SetCVar(CCVars.CrtUiEnabled, true);
                config.SetCVar(CCVars.CMULobbyTerminal, true);
                config.SetCVar(CCVars.CMULobbySignal, 0);
            });
            await Pair.RunTicksSync(2);
            await test(lobby);
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                config.SetCVar(CCVars.CMULobbyTerminal, terminal);
                config.SetCVar(CCVars.CrtUiEnabled, crt);
                config.SetCVar(CCVars.CMULobbySignal, signal);
                config.SetCVar(CCVars.ReducedMotion, motion);
                config.SetCVar(CCVars.CMULobbyKeyTones, sound);
            });
        }
    }

    private async Task Press(Control control, BoundKeyFunction function)
    {
        var point = new ScreenCoordinates(control.GlobalPixelPosition, control.Root!.Window!.Id);
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
            await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(function, state, point, true, default, default));
        await Pair.RunTicksSync(1);
    }

    private static void Submit(HistoryLineEdit input, string command)
    {
        input.Text = command;
        input.ForceSubmitText();
    }

    [Test]
    public void WarningLightsFollowTheTickerAndNeverContinueOverAPauseOrMapLoad()
    {
        Assert.That(CmuWatchPanel.Resolve(false, false, false, false, 32, false), Is.EqualTo(CmuWatchPhase.Standby));
        Assert.That(CmuWatchPanel.Resolve(false, false, false, false, 30, true), Is.EqualTo(CmuWatchPhase.Check));
        Assert.That(CmuWatchPanel.Resolve(false, false, false, false, 8, true), Is.EqualTo(CmuWatchPhase.Launch));
        Assert.That(CmuWatchPanel.Resolve(false, true, false, false, 8, true), Is.EqualTo(CmuWatchPhase.Hold));
        Assert.That(CmuWatchPanel.Resolve(false, true, false, true, 8, true), Is.EqualTo(CmuWatchPhase.Vote));
        Assert.That(CmuWatchPanel.Resolve(false, false, true, false, 8, true), Is.EqualTo(CmuWatchPhase.Loading));
        Assert.That(CmuWatchPanel.Resolve(true, false, false, false, 8, true), Is.EqualTo(CmuWatchPhase.Live));
    }

    [Test]
    public Task HoverKeepsTerminalAndGameControlsInPlace() => WithConsole(async lobby =>
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var styles = Client.ResolveDependency<IStylesheetManager>();
        await Client.WaitAssertion(() =>
        {
            var previous = ui.CurrentlyHovered;
            try
            {
                Check(lobby.FindControl<Button>("TerminalMode"));
                Check(lobby.FindControl<Button>("ResetOrbit"));
                using var game = new BoxContainer { Stylesheet = styles.SheetNano };
                foreach (var style in new[] { StyleNano.StyleClassCrtCommandCell, StyleNano.StyleClassCrtButton,
                             StyleNano.StyleClassCrtChatTab, StyleNano.StyleClassCrtChatChannelChip,
                             Content.Client.CMU14.Interface.Hud.CmuHudStyle.Command })
                {
                    var key = new Button { Name = style, Text = "Test", StyleClasses = { style } };
                    game.AddChild(key);
                    Check(key);
                    var rest = Geometry(key);
                    key.Pressed = true;
                    Assert.That(Geometry(key), Is.EqualTo(rest), key.Name);
                    key.Pressed = false;
                    key.Disabled = true;
                    Assert.That(Geometry(key), Is.EqualTo(rest), key.Name);
                }
            }
            finally
            {
                ui.SetHovered(previous);
            }

            void Check(Button button)
            {
                ui.SetHovered(null);
                var rest = Geometry(button);
                ui.SetHovered(button);
                Assert.That(button.IsHovered, Is.True, button.Name);
                Assert.That(Geometry(button), Is.EqualTo(rest), button.Name);
                ui.SetHovered(null);
                Assert.That(Geometry(button), Is.EqualTo(rest), button.Name);
            }

            static (Vector2, UIBox2) Geometry(Button button)
            {
                button.DoStyleUpdate();
                Assert.That(button.TryGetStyleProperty<StyleBox>(ContainerButton.StylePropertyStyleBox, out var style));
                var box = button.StyleBoxOverride ?? style!;
                return (box.MinimumSize, box.GetContentBox(new UIBox2(0, 0, 160, 42), 1));
            }
        });
    });

    [Test]
    public Task CreditsMoveIntoAudioAndReturnWithTheClassicLayout() => WithConsole(async lobby =>
    {
        var config = Client.ResolveDependency<IConfigurationManager>();
        var credits = lobby.FindControl<BoxContainer>("Credits");
        var input = lobby.FindControl<HistoryLineEdit>("OsInput");
        var workspace = lobby.FindControl<CmuDesktopWorkspace>("DesktopWindows");
        await Client.WaitPost(() => Submit(input, "audio"));
        await Pair.RunTicksSync(2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(credits.Visible, Is.False);
            Assert.That(workspace.Active?.Id, Is.EqualTo("audio"));
            var body = workspace.Active!.Body;
            Assert.That(body.Children.OfType<DevInfoBanner>().Single().VisibleInTree, Is.True);
            Assert.That(body.Children.OfType<RichTextLabel>().Any(label => label.Text == lobby.LobbyBackground.Text), Is.True);
            config.SetCVar(CCVars.CMULobbyTerminal, false);
            Assert.That(credits.Visible, Is.True);
            config.SetCVar(CCVars.CMULobbyTerminal, true);
            Assert.That(credits.Visible, Is.False);
        });
    });

    [Test]
    public Task ArchiveKeepsItsOwnQueryAndErrorsNeverEchoInputIntoTheLog() => WithConsole(async lobby =>
    {
        var input = lobby.FindControl<HistoryLineEdit>("OsInput");
        var workspace = lobby.FindControl<CmuDesktopWorkspace>("DesktopWindows");
        var ticker = Client.ResolveDependency<IEntityManager>().System<ClientGameTicker>();
        var ready = ticker.AreWeReady;
        await Client.WaitPost(() => Submit(input, "archive"));
        await Pair.RunTicksSync(2);
        var archive = workspace.Active!.Body.Children.OfType<CmuServiceArchive>().Single();
        var query = archive.FindControl<LineEdit>("IndexSearch");
        await Client.WaitPost(() =>
        {
            query.SetText("no_match_955", true);
            Submit(input, "home");
            Submit(input, "archive");
        });
        await Pair.RunTicksSync(2);
        await Client.WaitAssertion(() =>
        {
            Assert.That(archive.VisibleInTree, Is.True);
            Assert.That(query.Text, Is.EqualTo("no_match_955"));
            Assert.That(archive.FindControl<Label>("Matches").Text, Does.StartWith("0 /"));
        });
        await Press(archive.FindControl<Button>("CertPage"), EngineKeyFunctions.UIClick);
        await Client.WaitAssertion(() =>
        {
            Assert.That(query.Text, Is.Empty);
            Assert.That(archive.FindControl<Button>("CertPage").Pressed, Is.True);
            Assert.That(ticker.AreWeReady, Is.EqualTo(ready));
            Submit(input, "unsupported_private_payload");
            Submit(input, "log");
        });
        await Pair.RunTicksSync(2);
        var log = workspace.Active!;
        var alerts = log.Body.Children.OfType<BoxContainer>().Single().Children.OfType<Button>()
            .Single(b => b.Name == "Channel_alerts");
        await Press(alerts, EngineKeyFunctions.UIClick);
        await Client.WaitAssertion(() =>
        {
            var rows = log.Body.Children.OfType<Button>().ToArray();
            Assert.That(rows.Any(r => r.ToolTip == Loc.GetString("cmu-os-invalid")), Is.True);
            Assert.That(rows.All(r => r.Text?.Contains("unsupported_private_payload") != true), Is.True);
            Assert.That(rows.Any(r => r.ToolTip == Loc.GetString("cmu-event-connected")), Is.False);
            Submit(input, "home");
        });
    });

    [Test]
    public Task BriefingAndJournalShareTheSameLiveDesktop() => WithConsole(async lobby =>
    {
        var ticker = Client.ResolveDependency<IEntityManager>().System<ClientGameTicker>();
        var workspace = lobby.FindControl<CmuDesktopWorkspace>("DesktopWindows");
        var input = lobby.FindControl<HistoryLineEdit>("OsInput");
        var ready = ticker.AreWeReady;
        var originalButton = lobby.ReadyButton;
        await Client.WaitPost(() => Submit(input, "  BRIEF "));
        await Pair.RunTicksSync(2);
        var window = workspace.Active!;
        var briefing = window.Body.Children.OfType<CmuBriefingPanel>().Single();
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Id, Is.EqualTo("intel"));
            Assert.That(briefing.VisibleInTree, Is.True);
            Assert.That(briefing.Mode.Text, Is.EqualTo(ticker.CurrentGamemodeTitle));
            var mapDisabled = lobby.FindControl<Button>("SurfaceMap").Disabled;
            Assert.That(briefing.Map.Disabled, Is.EqualTo(mapDisabled));
            Assert.That(briefing.Path.Disabled, Is.EqualTo(mapDisabled));
            Assert.That(briefing.Ready.Disabled,
                Is.EqualTo(!ticker.IsGameStarted && (!originalButton.Visible || originalButton.Disabled)));
        });

        await Press(briefing.JournalButton, EngineKeyFunctions.UIClick);
        var journal = workspace.Active!;
        Assert.That(journal.Id, Is.EqualTo("log"));
        Button net = default!;
        await Client.WaitAssertion(() =>
        {
            var connected = Loc.GetString("cmu-event-connected");
            net = journal.Body.Children.OfType<Button>().Single(row => row.ToolTip == connected);
        });
        await Press(net, EngineKeyFunctions.UIClick);
        await Client.WaitAssertion(() =>
        {
            Assert.That(workspace.Active, Is.SameAs(window));
            Assert.That(window.Body.Children.Single(), Is.SameAs(briefing));
            Assert.That(workspace.Children.OfType<CmuDesktopWindow>().Count(w => w.Id == "intel"), Is.EqualTo(1));
        });

        await Press(briefing.Crew, EngineKeyFunctions.UIClick);
        await Client.WaitAssertion(() =>
        {
            Assert.That(workspace.Active?.Id, Is.EqualTo("manifest"));
            Submit(input, "orbit");
            Assert.That(workspace.Active, Is.Null);
            Assert.That(lobby.ReadyButton, Is.SameAs(originalButton));
            Assert.That(ticker.AreWeReady, Is.EqualTo(ready), "Navigation cannot change readiness.");
        });
    });

    [Test]
    public Task TerminalCompletesCyclesAndKeepsItsOwnHistory() => WithConsole(async lobby =>
    {
        var workspace = lobby.FindControl<CmuDesktopWorkspace>("DesktopWindows");
        var prompt = lobby.FindControl<HistoryLineEdit>("OsInput");
        var response = lobby.FindControl<Label>("OsResponse");
        await Client.WaitPost(() => Submit(prompt, "help"));
        await Pair.RunTicksSync(2);
        var window = workspace.Active!;
        var editor = window.Body.Children.OfType<HistoryLineEdit>().Single();
        await Client.WaitAssertion(() =>
        {
            Assert.That(window.Id, Is.EqualTo("terminal"));
            Assert.That(prompt.Text, Is.Empty);
            Assert.That(prompt.History.Last(), Is.EqualTo("help"));
            Assert.That(editor.HasKeyboardFocus(), Is.True);
            editor.Text = "ST";
        });
        foreach (var expected in new[] { "stats", "status", "stats" })
        {
            await Press(editor, EngineKeyFunctions.TextTabComplete);
            await Client.WaitAssertion(() =>
            {
                Assert.That(editor.Text, Is.EqualTo(expected));
                Assert.That(editor.CursorPosition, Is.EqualTo(expected.Length));
                Assert.That(editor.History, Is.Empty);
            });
        }

        await Client.WaitPost(() => editor.Text = "unsupported_command");
        await Press(editor, EngineKeyFunctions.TextSubmit);
        await Client.WaitAssertion(() =>
        {
            Assert.That(workspace.Active, Is.SameAs(window));
            Assert.That(response.Text, Is.EqualTo(Loc.GetString("cmu-os-invalid")));
            Assert.That(editor.Text, Is.Empty);
            Assert.That(editor.History.Last(), Is.EqualTo("unsupported_command"));
            editor.Text = "br";
        });
        await Press(editor, EngineKeyFunctions.TextTabComplete);
        await Press(editor, EngineKeyFunctions.TextSubmit);
        await Client.WaitAssertion(() =>
        {
            Assert.That(workspace.Active?.Id, Is.EqualTo("intel"));
            Assert.That(editor.History.Last(), Is.EqualTo("brief"));
            Assert.That(prompt.History.Last(), Is.EqualTo("help"));
            Assert.That(response.Text, Is.Empty);
            Submit(prompt, "reboot");
            Assert.That(workspace.Active, Is.Null);
            Assert.That(lobby.FindControl<CmuDesktopBoot>("DesktopBoot").Active, Is.False);
            Assert.That(response.Text, Is.EqualTo(Loc.GetString("cmu-os-no-boot")));
        });
    });

    [Test]
    public Task DialogThemeIsScopedAndRestoresInheritedAndExplicitSheets() => WithConsole(async lobby =>
    {
        var config = Client.ResolveDependency<IConfigurationManager>();
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var styles = Client.ResolveDependency<IStylesheetManager>();
        var capture = lobby.FindControl<CrtScreenControl>("LobbyCrt");
        var globalIntensity = config.GetCVar(CCVars.CMUCrtEffectIntensity);
        var menu = config.GetCVar(CCVars.CMUCrtMenuEffect);
        await Client.WaitAssertion(() =>
        {
            var native = new DefaultWindow();
            var selection = new JoinRoundWindow();
            var tip = new Tooltip { Text = "test" };
            var custom = new Control { Stylesheet = styles.SheetSystem };
            var links = lobby.FindControl<LinkBanner>("LinkBanner");
            var rules = links.Children.Single().Children.OfType<Button>().First().Label;
            Font LinkFont()
            {
                rules.DoStyleUpdate();
                Assert.That(rules.TryGetStyleProperty<Font>(Label.StylePropertyFont, out var font));
                return font!;
            }

            try
            {
                config.SetCVar(CCVars.CMULobbyTerminal, false);
                config.SetCVar(CCVars.CMUCrtMenuEffect, true);
                config.SetCVar(CCVars.CMUCrtEffectIntensity, 0.5f);
                native.OpenCentered();
                ui.PopupRoot.AddChild(custom);
                Assert.That(native.Stylesheet, Is.Null);
                Assert.That(capture.LocalIntensity, Is.Null);
                var standard = LinkFont();

                config.SetCVar(CCVars.CMULobbyTerminal, true);
                Assert.That(LinkFont(), Is.Not.SameAs(standard));
                selection.OpenCentered();
                ui.PopupRoot.AddChild(tip);
                var sheet = native.Stylesheet;
                Assert.That(sheet, Is.Not.Null);
                Assert.That(sheet, Is.Not.SameAs(styles.SheetNano));
                Assert.That(selection.Stylesheet, Is.SameAs(sheet));
                Assert.That(tip.Stylesheet, Is.SameAs(lobby.Stylesheet));
                Assert.That(custom.Stylesheet, Is.SameAs(styles.SheetSystem));
                Assert.That(ui.Stylesheet, Is.SameAs(styles.SheetNano));

                config.SetCVar(CCVars.CMULobbySignal, 60);
                Assert.That(capture.LocalIntensity, Is.EqualTo(0.6f));
                config.SetCVar(CCVars.CMULobbySignal, 0);
                Assert.That(capture.LocalIntensity, Is.Zero);
                Assert.That(native.Stylesheet, Is.SameAs(sheet), "Signal intensity must not replace the dialog theme.");
                Assert.That(config.GetCVar(CCVars.CMUCrtEffectIntensity), Is.EqualTo(0.5f));

                tip.Orphan();
                Assert.That(tip.Stylesheet, Is.Null);
                selection.Close();
                Assert.That(selection.Stylesheet, Is.SameAs(styles.SheetNano));
                selection.OpenCentered();
                Assert.That(selection.Stylesheet, Is.SameAs(sheet));

                config.SetCVar(CCVars.CMULobbyTerminal, false);
                Assert.That(native.Stylesheet, Is.Null);
                Assert.That(selection.Stylesheet, Is.SameAs(styles.SheetNano));
                Assert.That(lobby.Stylesheet, Is.SameAs(styles.SheetNano));
                Assert.That(LinkFont(), Is.SameAs(standard));
                Assert.That(capture.LocalIntensity, Is.Null);

                config.SetCVar(CCVars.CMULobbyTerminal, true);
                config.SetCVar(CCVars.CrtUiEnabled, false);
                Assert.That(native.Stylesheet, Is.Null);
                Assert.That(selection.Stylesheet, Is.SameAs(styles.SheetNano));
                Assert.That(custom.Stylesheet, Is.SameAs(styles.SheetSystem));
                Assert.That(native.IsOpen && selection.IsOpen, Is.True);
            }
            finally
            {
                custom.Orphan();
                tip.Orphan();
                selection.Close();
                native.Close();
                config.SetCVar(CCVars.CMUCrtEffectIntensity, globalIntensity);
                config.SetCVar(CCVars.CMUCrtMenuEffect, menu);
            }
        });
    });

    [Test]
    public Task ReusedScreenStartsWithFreshHistoryAndAnEmptyWorkspace() => WithConsole(async lobby =>
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var workspace = lobby.FindControl<CmuDesktopWorkspace>("DesktopWindows");
        var input = lobby.FindControl<HistoryLineEdit>("OsInput");
        var response = lobby.FindControl<Label>("OsResponse");
        var tasks = lobby.FindControl<BoxContainer>("TaskButtons");
        var ready = lobby.ReadyButton;

        await Client.WaitAssertion(() =>
        {
            var dialog = new DefaultWindow();
            try
            {
                dialog.OpenCentered();
                Submit(input, "log");
                var previousLog = workspace.Active!;
                Assert.That(previousLog.Id, Is.EqualTo("log"));
                Submit(input, "unsupported_command");
                Assert.That(input.History, Is.Not.Empty);
                Assert.That(response.Text, Is.Not.Empty);
                Assert.That(dialog.Stylesheet, Is.Not.Null);
                input.Text = "draft";

                // Exercise the normal screen hooks in a single client dispatch. The
                // server stays in the lobby and no ready or join request is sent.
                ui.UnloadScreen();
                try
                {
                    Assert.That(dialog.Stylesheet, Is.Null);
                    Assert.That(previousLog.Parent, Is.Null);
                    Assert.That(workspace.Active, Is.Null);
                    Assert.That(tasks.ChildCount, Is.Zero);
                    Assert.That(input.History, Is.Empty);
                    Assert.That(input.HistoryIndex, Is.Zero);
                }
                finally
                {
                    ui.LoadScreen<LobbyGui>();
                }

                Assert.That(ui.ActiveScreen, Is.SameAs(lobby));
                Assert.That(lobby.ReadyButton, Is.SameAs(ready));
                Assert.That(dialog.Stylesheet, Is.Not.Null);
                Assert.That(input.Text, Is.Empty);
                Assert.That(response.Text, Is.Empty);
                Assert.That(workspace.Children.OfType<CmuDesktopWindow>(), Is.Empty);
                Submit(input, "log");
                Assert.That(workspace.Active?.Id, Is.EqualTo("log"));
                Assert.That(workspace.Active, Is.Not.SameAs(previousLog));
                var rows = workspace.Active!.Body.Children.OfType<Button>().ToArray();
                Assert.That(rows.Count(b => b.ToolTip == Loc.GetString("cmu-event-connected")), Is.EqualTo(1));
                Assert.That(rows.Count(b => b.ToolTip == Loc.GetString("cmu-event-link")), Is.EqualTo(1));
            }
            finally
            {
                dialog.Close();
            }
        });
        await Pair.RunTicksSync(2);
    });
}
