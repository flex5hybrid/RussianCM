using System.Linq;
using Content.Client.CMU14.Lobby;
using Robust.Shared.Prototypes;
using Content.Client.CMU14.Interface;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Lobby;
using Robust.Shared.Maths;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture, NonParallelizable]
public sealed class CmuLobbyTerminalTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task QuickControlsCycleProfilesWithoutLosingTheChatDraft()
    {
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        var mode = lobby.FindControl<Button>("TerminalMode");
        var signal = lobby.FindControl<Button>("SignalMode");
        var input = lobby.Chat.ChatInput.Input;
        var previous = input.Text;
        var intensity = cfg.GetCVar(CCVars.CMUCrtEffectIntensity);
        var desktop = cfg.GetCVar(CCVars.CMULobbyTerminal);
        var preset = cfg.GetCVar(CCVars.CMULobbySignal);
        var enabled = cfg.GetCVar(CCVars.CrtUiEnabled);
        var menu = cfg.GetCVar(CCVars.CMUCrtMenuEffect);

        try
        {
            await Client.WaitPost(() =>
            {
                cfg.SetCVar(CCVars.CrtUiEnabled, true);
                cfg.SetCVar(CCVars.CMUCrtMenuEffect, true);
                cfg.SetCVar(CCVars.CMUCrtEffectIntensity, 0.5f);
                cfg.SetCVar(CCVars.CMULobbyTerminal, true);
                cfg.SetCVar(CCVars.CMULobbySignal, -1);
                input.Text = "Проверка фокуса";
            });
            await Pair.RunTicksSync(2);
            await ClickControl(lobby.FindControl<BaseButton>("CollapseButton"));
            await Client.WaitAssertion(() => Assert.That(input.VisibleInTree, Is.False));
            await Client.WaitPost(() => lobby.Chat.Focus());
            await Client.WaitAssertion(() =>
            {
                Assert.That(input.VisibleInTree, Is.True);
                Assert.That(input.HasKeyboardFocus(), Is.True);
                input.ReleaseKeyboardFocus();
            });
            foreach (var expected in new[] { 60, 0, 100 })
            {
                await ClickControl(signal);
                await Client.WaitAssertion(() =>
                    Assert.That(cfg.GetCVar(CCVars.CMULobbySignal), Is.EqualTo(expected)));
            }
            await ClickControl(mode);
            await Client.WaitAssertion(() => Assert.That(signal.Visible, Is.False));
            await ClickControl(mode);
            await Client.WaitAssertion(() =>
            {
                Assert.That(signal.Visible, Is.True);
                Assert.That(input.Text, Is.EqualTo("Проверка фокуса"));
                Assert.That(cfg.GetCVar(CCVars.CMUCrtEffectIntensity), Is.EqualTo(0.5f));
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                input.Text = previous;
                cfg.SetCVar(CCVars.CMULobbySignal, preset);
                cfg.SetCVar(CCVars.CMULobbyTerminal, desktop);
                cfg.SetCVar(CCVars.CMUCrtEffectIntensity, intensity);
                cfg.SetCVar(CCVars.CMUCrtMenuEffect, menu);
                cfg.SetCVar(CCVars.CrtUiEnabled, enabled);
            });
        }
    }

    [Test]
    public async Task EditorDoesNotLoseItsInstanceOrChatWhenSwitchingPanels()
    {
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        var clock = lobby.FindControl<Control>("ClockLayer");
        var header = lobby.FindControl<Control>("EditorHeader");
        var toggle = lobby.FindControl<Button>("EditorComms");
        var chat = lobby.Chat;
        var editor = lobby.CharacterSetupState;
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var previous = cfg.GetCVar(CCVars.CMULobbyTerminal);
        var sidebar = lobby.RightSide.Visible;
        try
        {
            await Client.WaitPost(() =>
            {
                cfg.SetCVar(CCVars.CMULobbyTerminal, true);
                lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup);
            });
            await Pair.RunTicksSync(2);
            await Client.WaitAssertion(() =>
            {
                Assert.That(header.VisibleInTree, Is.True);
                Assert.That(clock.Visible, Is.False);
                Assert.That(lobby.RightSide.Visible, Is.False);
                Assert.That(editor.VisibleInTree, Is.True);
            });
            var instance = editor.Children.Single();
            var ui = Client.ResolveDependency<IUserInterfaceManager>();
            var input = chat.ChatInput.Input;
            var draft = input.Text;
            await Client.WaitPost(() =>
            {
                input.Text = "Черновик";
                chat.Focus();
            });
            await Client.WaitAssertion(() =>
            {
                Assert.That(chat.Main, Is.True);
                Assert.That(input.VisibleInTree, Is.True, "Chat shortcut must reveal the editor chat");
                Assert.That(ui.KeyboardFocused, Is.SameAs(input));
                Assert.That(editor.Visible, Is.False);
            });
            await ClickControl(toggle);
            await Client.WaitAssertion(() =>
            {
                Assert.That(ui.KeyboardFocused, Is.Not.SameAs(input));
                Assert.That(input.Text, Is.EqualTo("Черновик"));
                Assert.That(editor.Visible, Is.True);
            });
            await Client.WaitPost(() => input.Text = draft);
            foreach (var showChat in new[] { true, false })
            {
                await ClickControl(toggle);
                await Client.WaitAssertion(() =>
                {
                    Assert.That(lobby.RightSide.Visible, Is.EqualTo(showChat));
                    Assert.That(editor.Visible, Is.EqualTo(!showChat));
                    Assert.That(editor.Children.Single(), Is.SameAs(instance));
                    Assert.That(lobby.Chat, Is.SameAs(chat));
                });
            }
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                lobby.SwitchState(LobbyGui.LobbyGuiState.Default);
                cfg.SetCVar(CCVars.CMULobbyTerminal, previous);
            });
        }
        await Client.WaitAssertion(() =>
        {
            Assert.That(clock.Visible, Is.True);
            Assert.That(header.Visible, Is.False);
            Assert.That(lobby.RightSide.Visible, Is.EqualTo(sidebar));
        });
    }

    [Test]
    public async Task LiveLineupTakesPriorityAndSurvivesOrbitNavigation()
    {
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        var lineup = lobby.Lineup;
        var host = lobby.FindControl<Control>("LineupHost");
        var select = lineup.ShowOrbit;
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var originalDesktop = cfg.GetCVar(CCVars.CMULobbyTerminal);
        var before = Server.CfgMan.GetCVar(CCVars.LobbyPartyTime);

        try
        {
            await Client.WaitPost(() => cfg.SetCVar(CCVars.CMULobbyTerminal, true));
            await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.LobbyPartyTime, true));
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() =>
            {
                Assert.That(lineup.VisibleInTree, Is.True);
                var entries = LobbyLineupShowcaseCommand.CreateEntries(Client.ResolveDependency<IPrototypeManager>(), 4);
                lineup.SetShowcase(entries);
                Assert.That(host.Visible, Is.True);
                Assert.That(lobby.Lineup, Is.SameAs(lineup));
            });
            await Pair.RunTicksSync(2);
            // In a cramped window the existing collapse button exposes the rest of the desktop.
            if (!select.VisibleInTree && lobby.RightSide.Visible)
            {
                var collapse = lobby.FindControl<TextureButton>("CollapseButton");
                await ClickControl(collapse);
            }

            await Client.WaitAssertion(() => Assert.That(select.VisibleInTree, Is.True));
            await ClickControl(select);
            await Client.WaitAssertion(() =>
            {
                Assert.That(host.Visible, Is.False);
                Assert.That(lobby.FindControl<CmuOrbitPlot>("Orbit").VisibleInTree, Is.True);
            });
            await ClickControl(lobby.FindControl<Button>("OrbitSwitch"));
            await Client.WaitAssertion(() =>
            {
                Assert.That(lineup.VisibleInTree, Is.True);
                Assert.That(lobby.Lineup, Is.SameAs(lineup));
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                lineup.SetShowcase(null);
                cfg.SetCVar(CCVars.CMULobbyTerminal, originalDesktop);
            });
            await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.LobbyPartyTime, before));
        }
    }

    [Test]
    public async Task FoldingClockPreservesItsPlacement()
    {
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var folded = cfg.GetCVar(CCVars.CMULobbyClockMinimized);
        var x = cfg.GetCVar(CCVars.CMULobbyClockX);
        var y = cfg.GetCVar(CCVars.CMULobbyClockY);
        try
        {
            await Client.WaitPost(() =>
            {
                cfg.SetCVar(CCVars.CMULobbyClockMinimized, false);
                cfg.SetCVar(CCVars.CMULobbyClockX, 0.8f);
                cfg.SetCVar(CCVars.CMULobbyClockY, 0.7f);
            });
            await Pair.RunTicksSync(2);
            foreach (var minimize in new[] { true, false })
            {
                await ClickControl(minimize ? lobby.ClockMinimizeButton : lobby.DockedClockButton);
                await Client.WaitAssertion(() =>
                {
                    Assert.That(cfg.GetCVar(CCVars.CMULobbyClockMinimized), Is.EqualTo(minimize));
                    Assert.That(lobby.RoundClock.VisibleInTree, Is.EqualTo(!minimize));
                    Assert.That(lobby.DockedClockButton.VisibleInTree, Is.EqualTo(minimize));
                    Assert.That(cfg.GetCVar(CCVars.CMULobbyClockX), Is.EqualTo(0.8f));
                    Assert.That(cfg.GetCVar(CCVars.CMULobbyClockY), Is.EqualTo(0.7f));
                });
            }
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                cfg.SetCVar(CCVars.CMULobbyClockX, x);
                cfg.SetCVar(CCVars.CMULobbyClockY, y);
                cfg.SetCVar(CCVars.CMULobbyClockMinimized, folded);
            });
        }
    }

    [Test]
    public async Task QueuedShowsResumeAtElapsedTimeAndRestoreSoundPreference()
    {
        await Client.WaitAssertion(() =>
        {
            var root = Client.ResolveDependency<IUserInterfaceManager>().WindowRoot;
            foreach (var kind in Enum.GetValues<LobbyPartyShow>())
            foreach (var sound in new[] { true, false })
            {
                var message = new LobbyPartyShowEvent(kind, 123, [], true);
                var show = new LobbyPartyShowControl(message, [], false, sound);
                root.AddChild(show);
                try
                {
                    show.Measure(new System.Numerics.Vector2(1280, 720));
                    show.Arrange(new UIBox2(0, 0, 1280, 720));
                    show.StartAt(6f);
                    Assert.That(show.Elapsed, Is.EqualTo(6f));
                    Assert.That(show.Finished, Is.False);
                    Assert.That(show.SoundEnabled, Is.EqualTo(sound));
                    show.Advance(0.25f);
                    Assert.That(show.Elapsed, Is.EqualTo(6.25f));
                }
                finally
                {
                    show.Release();
                }
            }
        });
        await Pair.RunTicksSync(2);
    }

    [Test]
    public async Task DesktopApplicationsKeepOneInstanceAndRestoreTheSameControls()
    {
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        var desktop = cfg.GetCVar(CCVars.CMULobbyTerminal);
        var workspace = lobby.FindControl<CmuDesktopWorkspace>("DesktopWindows");
        var tasks = lobby.FindControl<BoxContainer>("TaskButtons");
        var ready = lobby.ReadyButton;
        var observe = lobby.ObserveButton;
        var intel = lobby.FindControl<Button>("OsDispatch");
        var programs = lobby.FindControl<BoxContainer>("ProgramList");

        try
        {
            await Client.WaitPost(() => cfg.SetCVar(CCVars.CMULobbyTerminal, true));
            await Pair.RunTicksSync(2);
            await Client.WaitAssertion(() =>
            {
                Assert.That(programs.Children.OfType<ContainerButton>().Count(), Is.EqualTo(12));
                Assert.That(ready.Parent?.Parent, Is.SameAs(lobby.FindControl<BoxContainer>("FooterActions")));
                Assert.That(observe.Parent?.Parent, Is.SameAs(ready.Parent?.Parent));
            });
            await ClickControl(intel);
            var first = workspace.Children.Single();
            await ClickControl(intel);
            await Client.WaitAssertion(() =>
            {
                Assert.That(workspace.Children.Single(), Is.SameAs(first));
                Assert.That(tasks.ChildCount, Is.EqualTo(1));
            });
            await ClickControl(lobby.FindControl<Button>("OsHome"));
            await Client.WaitAssertion(() => Assert.That(first.Visible, Is.False));
            await ClickControl(tasks.Children.Single());
            await Client.WaitAssertion(() => Assert.That(first.Visible, Is.True));
            await Client.WaitPost(() => cfg.SetCVar(CCVars.CMULobbyTerminal, false));
            await Client.WaitAssertion(() =>
            {
                Assert.That(workspace.Visible, Is.False);
                Assert.That(ready.Parent?.Parent, Is.SameAs(lobby.FindControl<BoxContainer>("ActionButtons")));
                Assert.That(lobby.ReadyButton, Is.SameAs(ready));
                Assert.That(lobby.ObserveButton, Is.SameAs(observe));
            });
        }
        finally
        {
            await Client.WaitPost(() => cfg.SetCVar(CCVars.CMULobbyTerminal, desktop));
        }
    }


    [Test]
    public async Task TacticalControlsKeepTheRouteSeparateFromOtherFloorsAndTheRuler()
    {
        var model = new CmuSurveyModel();
        CmuSurveyPanel panel = default!;
        var tracked = false;
        await Client.WaitPost(() =>
        {
            var chart = Client.ResolveDependency<IPrototypeManager>()
                .EnumeratePrototypes<CmuLobbySurveyPrototype>()
                .Single(p => p.ID == "StableGarrisonRedux");
            model.Update(new LobbyOrbitInfo { MapId = chart.ID }, chart.ID, chart);
            panel = new CmuSurveyPanel(model, () => tracked = true);
            Client.ResolveDependency<IUserInterfaceManager>().WindowRoot.AddChild(panel);
        });

        try
        {
            await Pair.RunTicksSync(2);
            Button ButtonOf(string id) => panel.FindControl<Button>(id);
            var list = panel.FindControl<BoxContainer>("SiteList");
            var search = panel.FindControl<LineEdit>("Filter");
            await ClickControl(ButtonOf("RouteMode"));
            await ClickControl(ButtonOf("Objects"));
            await ClickControl(list.Children.First());
            await Client.WaitAssertion(() =>
            {
                Assert.That(model.Routing, Is.True);
                Assert.That(model.Selected?.Landing, Is.True);
                Assert.That(model.Route.Count, Is.EqualTo(1));
                Assert.That(ButtonOf("Locate").Disabled, Is.False);
            });
            await ClickControl(ButtonOf("Locate"));
            Assert.That(tracked, Is.True);
            await ClickControl(ButtonOf("Key"));
            var transitIndex = model.Sites.Select(s => s.Kind).Distinct().Order().ToList().IndexOf(CmuSurveyKind.Transit);
            await ClickControl(list.Children.ElementAt(transitIndex + 1));
            await Client.WaitAssertion(() =>
            {
                Assert.That(model.Filter, Is.EqualTo(CmuSurveyKind.Transit));
                Assert.That(list.ChildCount, Is.EqualTo(model.Sites.Count(s => s.TargetZ != null)));
            });
            await ClickControl(list.Children.First());
            var target = model.Selected!.TargetZ;
            await ClickControl(ButtonOf("Cross"));
            await Client.WaitAssertion(() =>
            {
                Assert.That(model.Level, Is.EqualTo(target));
                Assert.That(model.Pin, Is.Null);
                Assert.That(ButtonOf("Locate").Disabled, Is.True);
                Assert.That(model.Filter, Is.Null);
            });
            await ClickControl(ButtonOf("Deck"));
            await ClickControl(ButtonOf("Stops"));
            await ClickControl(list.Children.First());
            await Client.WaitAssertion(() =>
            {
                Assert.That(model.Level, Is.Zero);
                Assert.That(model.Waypoint, Is.Zero);
                Assert.That(model.Route.Count, Is.EqualTo(2));
            });
            await ClickControl(ButtonOf("Undo"));
            await ClickControl(ButtonOf("Ruler"));
            await Client.WaitAssertion(() =>
            {
                Assert.That(model.Routing, Is.False);
                Assert.That(model.Measure, Is.True);
                Assert.That(model.Route.Count, Is.EqualTo(1));
                Assert.That(model.Pin, Is.Null);
            });
            await Client.WaitPost(() => search.SetText("site_that_does_not_exist", true));
            await Client.WaitAssertion(() => Assert.That(list.Children.OfType<Button>(), Is.Empty));
            await ClickControl(ButtonOf("Reset"));
            await Client.WaitAssertion(() => Assert.That(list.ChildCount, Is.EqualTo(model.Sites.Count)));
        }
        finally
        {
            await Client.WaitPost(() => panel.Orphan());
        }
    }

    private async Task ClickControl(Control control)
    {
        var position = new ScreenCoordinates(control.GlobalPixelPosition, control.Root!.Window!.Id);
        foreach (var key in new[] { BoundKeyState.Down, BoundKeyState.Up })
            await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                key, position, true, default, default));
        await Pair.RunTicksSync(1);
    }

    [Test]
    public async Task SignalAndDesktopDoNotReplaceLiveControlsOrChangeGlobalSettings()
    {
        await Client.WaitAssertion(() =>
        {
            var cfg = Client.ResolveDependency<IConfigurationManager>();
            var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
            var ready = lobby.ReadyButton;
            var chat = lobby.Chat;
            var lineup = lobby.Lineup;
            var capture = lobby.FindControl<CrtScreenControl>("LobbyCrt");
            var glass = lobby.FindControl<CmuDesktopGlass>("Glass");
            var chatEffect = lobby.FindControl<CrtScanlineOverlay>("ChatScanlines");
            var bar = lobby.FindControl<BoxContainer>("TerminalBar");
            var global = cfg.GetCVar(CCVars.CMUCrtEffectIntensity);
            var initialMenu = cfg.GetCVar(CCVars.CMUCrtMenuEffect);
            var initialDesktop = cfg.GetCVar(CCVars.CMULobbyTerminal);
            var initialSignal = cfg.GetCVar(CCVars.CMULobbySignal);
            var initialCrt = cfg.GetCVar(CCVars.CrtUiEnabled);
            try
            {
                cfg.SetCVar(CCVars.CrtUiEnabled, true);
                cfg.SetCVar(CCVars.CMUCrtMenuEffect, true);
                cfg.SetCVar(CCVars.CMUCrtEffectIntensity, 0.5f);
                cfg.SetCVar(CCVars.CMULobbyTerminal, true);
                cfg.SetCVar(CCVars.CMULobbySignal, -1);
                Assert.That(bar.Visible, Is.True);
                Assert.That(capture.LocalIntensity, Is.EqualTo(1f));
                cfg.SetCVar(CCVars.CMUCrtEffectIntensity, 0.35f);
                Assert.That(capture.LocalIntensity, Is.EqualTo(0.35f));

                foreach (var percent in new[] { 0, 60, 100 })
                {
                    cfg.SetCVar(CCVars.CMULobbySignal, percent);
                    Assert.That(capture.LocalIntensity, Is.EqualTo(percent / 100f));
                    Assert.That(glass.Visible, Is.EqualTo(percent > 0));
                    Assert.That(chatEffect.LocalIntensity, Is.Null);
                    Assert.That(cfg.GetCVar(CCVars.CMUCrtEffectIntensity), Is.EqualTo(0.35f));
                }

                cfg.SetCVar(CCVars.CMUCrtMenuEffect, false);
                Assert.That(glass.Visible, Is.False);
                Assert.That(capture.LocalIntensity, Is.Zero);
                cfg.SetCVar(CCVars.CMULobbyTerminal, false);
                Assert.That(capture.LocalIntensity, Is.Null);
                Assert.That(bar.Visible, Is.False);
                Assert.That(lobby.FindControl<Control>("LineupHost").Visible, Is.True);
                Assert.That(lobby.ReadyButton, Is.SameAs(ready));
                Assert.That(lobby.Chat, Is.SameAs(chat));
                Assert.That(lobby.Lineup, Is.SameAs(lineup));
            }
            finally
            {
                cfg.SetCVar(CCVars.CMULobbySignal, initialSignal);
                cfg.SetCVar(CCVars.CMULobbyTerminal, initialDesktop);
                cfg.SetCVar(CCVars.CMUCrtEffectIntensity, global);
                cfg.SetCVar(CCVars.CMUCrtMenuEffect, initialMenu);
                cfg.SetCVar(CCVars.CrtUiEnabled, initialCrt);
            }
        });
    }
}
