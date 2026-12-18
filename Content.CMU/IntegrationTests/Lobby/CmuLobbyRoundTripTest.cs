using System.Linq;
using System.Reflection;
using Content.Client._RMC14.RMCPlaytimeStats;
using Content.Client.CMU14.Lobby;
using Content.Client.CMU14.Yautja.Lobby;
using Content.Client.Gameplay;
using Content.Client.LateJoin;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Voting.UI;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Content.Server.CMU14.Yautja;
using Content.Server.Database;
using Content.Server.Players.JobWhitelist;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Presets;
using Content.Server.Mind;
using Content.Server.Station.Systems;
using Content.Server.Voting;
using Content.Server.Voting.Managers;
using Content.Shared.CCVar;
using Content.Shared.CMU14.Yautja;
using Content.Shared.GameTicking;
using Content.Shared.Preferences;
using Content.Shared.Roles.Jobs;
using Robust.Client.State;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture, NonParallelizable]
public sealed class CmuLobbyRoundTripTest : GameTest
{
    [TestPrototypes]
    private const string Station = """
        - type: gameMap
          id: CmuTerminalMap
          mapName: CmuTerminalMap
          mapPath: /Maps/Test/empty.yml
          minPlayers: 0
          stations:
            Empty:
              stationProto: StandardNanotrasenStation
              components:
              - type: StationNameSetup
                mapNameTemplate: Terminal Station
              - type: StationJobs
                availableJobs:
                  CmuTerminalOpen: [1, 1]
                  CmuTerminalFallback: [-1, -1]
        - type: job
          parent: CmuTerminalOpen
          id: CmuTerminalFallback
        - type: entity
          id: CmuTerminalTestStation
          name: Test station
          components:
          - type: StationJobs
            availableJobs: {}
        - type: job
          parent: CMJobBase
          id: CmuTerminalOpen
          name: au14-job-name-govforsquadrifleman
          icon: AU14JobIconGovRifleman
          playTimeTracker: AU14JobGOVFORSquadRifleman
        - type: job
          parent: CmuTerminalOpen
          id: CmuTerminalRestricted
          whitelisted: true
        - type: department
          parent: CMDepartmentBase
          id: CmuTerminalTestDepartment
          name: au14-department-govforces
          description: au14-department-govforces-description
          color: "#e3ce94"
          faction: govfor
          roles: [CmuTerminalOpen, CmuTerminalRestricted]
        """;

    // The pair retains custom station and job prototypes, whitelist changes and round state.
    public override PoolSettings PoolSettings => new() { InLobby = true, Fresh = true, Destructive = true };

    private int Subscribers<T>(string name)
    {
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        for (var type = cfg.GetType(); type != null; type = type.BaseType)
        {
            if (type.GetMethod("GetSubs", BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly) is not { } method)
                continue;
            return ((IEnumerable<Delegate>) method.Invoke(cfg, [name])!).Count(callback => callback.Target is T);
        }
        throw new MissingMethodException("GetSubs");
    }

    [Test]
    public async Task ClosingWindowsReleasesColorSubscriptions()
    {
        await Client.WaitAssertion(() =>
        {
            Check(new RMCPlaytimeStatsWindow());
            Check(new ObserveWarningWindow());
        });

        void Check<T>(T window) where T : BaseWindow
        {
            for (var i = 0; i < 2; i++)
            {
                window.OpenCentered();
                Assert.That(Subscribers<T>(CCVars.CrtUiColor.Name), Is.EqualTo(1), typeof(T).Name);
                window.Close();
                Assert.That(Subscribers<T>(CCVars.CrtUiColor.Name), Is.Zero, typeof(T).Name);
            }
        }
    }

    private async Task Click(Control control)
    {
        var point = new ScreenCoordinates(control.GlobalPixelPosition, control.Root!.Window!.Id);
        foreach (var key in new[] { BoundKeyState.Down, BoundKeyState.Up })
            await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                key, point, true, default, default));
        await Pair.RunTicksSync(2);
    }

    [Test]
    public async Task OpeningPersonnelDropsBothReadyFlagsJustLikeUnready()
    {
        var player = Pair.Player!;
        var round = Server.System<YautjaPredatorRoundSystem>();
        var ticker = Server.System<GameTicker>();
        var hunt = Client.System<YautjaHuntLobbySystem>();
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        await Server.WaitAssertion(() =>
        {
            ticker.PauseStart();
            Server.CfgMan.SetCVar(YautjaPredatorRoundCVars.RandomEnabled, false);
            Assert.That(round.TryInitializePredatorRound(out _), Is.True);
        });
        await Server.ResolveDependency<IServerDbManager>().SetYautjaWhitelistFlagsAsync(
            player.UserId.UserId, (int) YautjaWhitelistFlags.Yautja);
        await Server.ResolveDependency<JobWhitelistManager>().RefreshYautjaWhitelist(player.UserId);
        await Pair.RunTicksSync(10);
        foreach (var edit in new[] { false, true })
        {
            await Server.WaitAssertion(() => Assert.That(round.TrySetHuntReady(player, true, out _), Is.True));
            await Pair.RunTicksSync(10);
            await Client.WaitAssertion(() =>
            {
                Assert.That(hunt.HuntReady, Is.True);
                Assert.That(lobby.ReadyButton.Pressed, Is.True);
                Assert.That(lobby.ReadyButton.TryGetStyleProperty<Content.Client.Stylesheets.CrtStyleBox>(
                    ContainerButton.StylePropertyStyleBox, out var fill), Is.True);
                Assert.That(fill!.BackgroundColor.G, Is.GreaterThan(0.5f),
                    "The dark ready label needs its lit fill even in the pressed state.");
            });
            await Click(edit ? lobby.CharacterPreview.CharacterSetupButton : lobby.ReadyButton);
            await Pair.RunTicksSync(10);
            await Server.WaitAssertion(() =>
                Assert.That(ticker.PlayerGameStatuses[player.UserId], Is.EqualTo(PlayerGameStatus.NotReadyToPlay)));
            await Client.WaitAssertion(() =>
            {
                Assert.That(lobby.CharacterSetupState.Visible, Is.EqualTo(edit));
                Assert.That(lobby.ReadyButton.Pressed, Is.False);
                Assert.That(hunt.HuntReady, Is.False, $"Opening editor: {edit}");
            });
        }
    }

    [Test]
    public async Task TwoVotesSurviveThemeSwitchAndReleaseSubscriptions()
    {
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        var votes = Server.ResolveDependency<IVoteManager>();
        IVoteHandle first = null!;
        IVoteHandle second = null!;
        await Server.WaitPost(() =>
        {
            Server.System<GameTicker>().PauseStart();
            first = Create("Выбор маршрута");
            votes.Update();
        });
        await Pair.RunTicksSync(6);
        var popup = lobby.VoteContainer.Children.OfType<VotePopup>().Single();
        await Click(popup.FindControl<Button>("MinimizeButton"));
        await Server.WaitPost(() =>
        {
            second = Create("Выбор точки посадки");
            votes.Update();
        });
        await Pair.RunTicksSync(6);
        await Client.WaitAssertion(() =>
        {
            Assert.That(lobby.VoteContainer.Children.OfType<VotePopup>().Count(), Is.EqualTo(2));
            Assert.That(popup.VisibleInTree, Is.True);
        });
        await Click(lobby.FindControl<Button>("TerminalMode"));
        await Click(lobby.FindControl<Button>("TerminalMode"));
        await Client.WaitAssertion(() =>
        {
            Assert.That(popup.FindControl<Button>("RestoreButton").VisibleInTree, Is.True);
            Assert.That(Subscribers<VotePopup>(CCVars.CMUVoteUiLarge.Name), Is.EqualTo(2));
        });
        var other = lobby.VoteContainer.Children.OfType<VotePopup>().Single(vote => vote != popup);
        await Click(other.FindControl<Button>("MinimizeButton"));
        await Client.WaitPost(() =>
        {
            var prompt = lobby.FindControl<HistoryLineEdit>("OsInput");
            prompt.Text = "log";
            prompt.ForceSubmitText();
        });
        await Pair.RunTicksSync(2);
        var journal = lobby.FindControl<CmuDesktopWorkspace>("DesktopWindows").Active!;
        var ballot = journal.Body.Children.OfType<Button>().Single(row =>
            row.Text?.EndsWith($"#{popup.LobbyBallotId}", StringComparison.Ordinal) == true);
        await Click(ballot);
        await Client.WaitAssertion(() =>
        {
            Assert.That(popup.FindControl<Button>("MinimizeButton").VisibleInTree, Is.True);
            Assert.That(other.FindControl<Button>("RestoreButton").VisibleInTree, Is.True);
        });
        var options = popup.FindControl<GridContainer>("VoteOptionsContainer");
        await Click(options.Children.OfType<Button>().First());
        await Pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(first.VotesPerOption["alpha"], Is.EqualTo(1));
            Assert.That(second.VotesPerOption["alpha"], Is.Zero);
            first.Cancel();
            second.Cancel();
            votes.Update();
        });
        await Pair.RunTicksSync(5);
        await Client.WaitAssertion(() =>
        {
            Assert.That(lobby.VoteContainer.Children.OfType<VotePopup>(), Is.Empty);
            Assert.That(Subscribers<VotePopup>(CCVars.CMUVoteUiLarge.Name), Is.Zero);
        });

        IVoteHandle Create(string title) => votes.CreateVote(new VoteOptions
        {
            Title = title,
            InitiatorText = "Тест",
            CarryoverEnabled = false,
            Options = { ("Альфа", "alpha"), ("Браво", "bravo") },
        });
    }

    [Test]
    public async Task LiveLateJoinChangesPreserveFactionChoicesAndJobRequirements()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var lobby = ((LobbyState) Client.ResolveDependency<IStateManager>().CurrentState).Lobby!;
        await Server.WaitPost(() => Server.System<GameTicker>().StartRound());
        await Pair.RunTicksSync(10);
        EntityUid station = default;
        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(CCVars.GameRoleWhitelist, true);
            station = Server.EntMan.Spawn("CmuTerminalTestStation", MapCoordinates.Nullspace);
        });
        await Slots(1);
        await Client.WaitAssertion(() => Assert.That(Client.CfgMan.GetCVar(CCVars.GameRoleWhitelist), Is.True));
        await Click(lobby.JoinRoundButton);
        var choices = ui.WindowRoot.Children.OfType<JoinRoundWindow>().Single();
        await SetClosed(true);
        await Client.WaitAssertion(() =>
        {
            Assert.That(choices.FindControl<Label>("LateJoinNotice").VisibleInTree, Is.True);
            Assert.That(choices.JoinOtherButton.Disabled, Is.False);
            Assert.That(lobby.ObserveButton.Disabled, Is.False);
        });
        await Click(choices.JoinGovforButton);
        var jobs = ui.WindowRoot.Children.OfType<LateJoinGui>().Single();
        var notice = Descendants(jobs).OfType<Label>().Single(label => label.Name == "LateJoinNotice");
        await Client.WaitAssertion(() =>
        {
            Assert.That(Subscribers<JoinRoundWindow>(CCVars.CrtUiColor.Name), Is.Zero);
            Assert.That(notice.VisibleInTree, Is.True);
            Assert.That(Descendants(jobs).OfType<JobButton>().All(button => button.Disabled), Is.True);
        });
        await SetClosed(false);
        var restricted = Descendants(jobs).OfType<JobButton>().Single(b => b.JobId == "CmuTerminalRestricted");
        var row = Descendants(jobs).OfType<JobButton>().Single(b => b.JobId == "CmuTerminalOpen");
        await Client.WaitAssertion(() =>
        {
            Assert.That(notice.Visible, Is.False);
            Assert.That(row.VisibleInTree, Is.True, "Row was replaced");
            Assert.That(row.Amount, Is.EqualTo(1));
            Assert.That(row.RequirementsDenied, Is.False, "Profile cannot use this fixture job");
            Assert.That(row.Disabled, Is.False);
        });
        await Slots(0);
        await Client.WaitAssertion(() => Assert.That(row.Disabled, Is.True));
        await Slots(1);
        await Client.WaitAssertion(() =>
        {
            Assert.That(row.Disabled, Is.False);
            Assert.That(restricted.RequirementsDenied, Is.True);
            Assert.That(restricted.Disabled, Is.True);
        });
        await Click(lobby.JoinRoundButton);
        var next = ui.WindowRoot.Children.OfType<JoinRoundWindow>().Single();
        await Click(next.JoinOpforButton);
        await Client.WaitAssertion(() =>
        {
            Assert.That(ui.WindowRoot.Children.OfType<LateJoinGui>().Count(), Is.EqualTo(2));
            Assert.That(Subscribers<LateJoinGui>(CCVars.CrtUiColor.Name), Is.EqualTo(2));
        });
        await SetClosed(true);
        await Client.WaitAssertion(() =>
        {
            Assert.That(row.VisibleInTree && !row.Disabled, Is.False);
            Assert.That(notice.VisibleInTree, Is.True);
        });
        await Server.WaitPost(() =>
        {
            Server.System<GameTicker>().RestartRound();
            Server.System<GameTicker>().PauseStart();
        });
        await Pair.RunTicksSync(12);
        await Client.WaitAssertion(() =>
        {
            Assert.That(jobs.IsOpen, Is.False);
            Assert.That(Subscribers<LateJoinGui>(CCVars.CrtUiColor.Name), Is.Zero);
            Assert.That(lobby.ReadyButton.Disabled, Is.False);
        });

        async Task Slots(int count)
        {
            await Server.WaitPost(() =>
            {
                Assert.That(Server.System<StationJobsSystem>().TrySetJobSlot(station,
                    "CmuTerminalOpen", count, createSlot: true), Is.True);
                Assert.That(Server.System<StationJobsSystem>().TrySetJobSlot(station,
                    "CmuTerminalRestricted", count, createSlot: true), Is.True);
            });
            await Pair.RunTicksSync(5);
        }

        async Task SetClosed(bool value)
        {
            await Server.WaitPost(() => Server.CfgMan.SetCVar(CCVars.GameDisallowLateJoins, value));
            await Pair.RunTicksSync(5);
        }

    }

    private static IEnumerable<Control> Descendants(Control root)
    {
        foreach (var child in root.Children)
        {
            yield return child;
            foreach (var item in Descendants(child))
                yield return item;
        }
    }

    [Test]
    public async Task TerminalJobButtonSpawnsSelectedRole()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var state = Client.ResolveDependency<IStateManager>();
        var lobby = ((LobbyState) state.CurrentState).Lobby!;
        Server.CfgMan.SetCVar(CCVars.GameMap, "CmuTerminalMap");
        await Pair.SetJobPriorities(("CmuTerminalFallback", JobPriority.High));
        await Server.WaitPost(() =>
        {
            var ticker = Server.System<GameTicker>();
            ticker.SetGamePreset((GamePresetPrototype) null!);
            ticker.StartRound();
        });
        await Pair.RunTicksSync(10);
        await Click(lobby.FindControl<Button>("OsDispatch"));
        var brief = Descendants(lobby).OfType<CmuBriefingPanel>().Single();
        await Click(brief.Ready);
        var choices = ui.WindowRoot.Children.OfType<JoinRoundWindow>().Single();
        await Click(choices.JoinGovforButton);
        var jobs = ui.WindowRoot.Children.OfType<LateJoinGui>().Single();
        var selected = Descendants(jobs).OfType<JobButton>().Single(row => row.JobId == "CmuTerminalOpen");
        await Client.WaitAssertion(() =>
        {
            Assert.That(selected.VisibleInTree, Is.True);
            Assert.That(selected.Disabled, Is.False);
        });
        await Click(selected);
        await Pair.RunTicksSync(12);
        await Server.WaitAssertion(() =>
        {
            var session = Server.PlayerMan.Sessions.Single();
            Assert.That(session.AttachedEntity, Is.Not.Null);
            var mind = Server.System<MindSystem>().GetMind(session.AttachedEntity!.Value);
            Assert.That(Server.System<SharedJobSystem>().MindTryGetJobId(mind, out var actual));
            Assert.That(actual, Is.EqualTo("CmuTerminalOpen"));
        });
        await Client.WaitAssertion(() =>
        {
            Assert.That(state.CurrentState, Is.TypeOf<GameplayState>());
            Assert.That(jobs.IsOpen, Is.False);
            Assert.That(Subscribers<LateJoinGui>(CCVars.CrtUiColor.Name), Is.Zero);
        });
    }

    [Test]
    public async Task ObserverAndRestartRestoreOneTerminal()
    {
        var state = Client.ResolveDependency<IStateManager>();
        var cfg = Client.ResolveDependency<IConfigurationManager>();
        var before = (LobbyState) state.CurrentState;
        var initial = before.Lobby!;
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var sweeps = new List<CmuDeploymentSweep>();
        void Capture(StateChangedEventArgs args)
        {
            if (ui.ActiveScreen != null)
                sweeps.AddRange(ui.ActiveScreen.Children.OfType<CmuDeploymentSweep>());
        }

        await Client.WaitPost(() =>
        {
            state.OnStateChanged += Capture;
            cfg.SetCVar(CCVars.CrtUiEnabled, true);
            cfg.SetCVar(CCVars.CMUCrtMenuEffect, true);
            cfg.SetCVar(CCVars.CMUCrtEffectIntensity, 0.5f);
            cfg.SetCVar(CCVars.ReducedMotion, false);
            cfg.SetCVar(CCVars.CMULobbySignal, 60);
            cfg.SetCVar(CCVars.CMULobbyTerminal, true);
            initial.FindControl<LineEdit>("OsInput").Text = "old round";
        });
        await Server.WaitAssertion(() =>
        {
            var ticker = Server.System<GameTicker>();
            ticker.StartRound();
            Assert.That(ticker.RunLevel, Is.EqualTo(GameRunLevel.InRound));
        });
        await Pair.RunTicksSync(10);
        await Client.WaitAssertion(() =>
        {
            Assert.That(sweeps, Is.Empty, "The round started but the player is still in the lobby.");
            Assert.That(initial.ReadyButton.Visible, Is.False);
            Assert.That(initial.JoinRoundButton.Visible, Is.True);
            Assert.That(initial.ObserveButton.Disabled, Is.False);
            Assert.That(Subscribers<LobbyGui>(CCVars.CMULobbySignal.Name), Is.EqualTo(1));
        });
        await Client.WaitPost(() => before.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup));
        await Pair.RunTicksSync(2);
        await Client.WaitAssertion(() => Assert.That(initial.CharacterSetupState.VisibleInTree, Is.True));
        await Server.WaitPost(() => Server.System<GameTicker>().JoinAsObserver(Server.PlayerMan.Sessions.Single()));
        await Pair.RunTicksSync(12);
        await Client.WaitAssertion(() =>
        {
            Assert.That(state.CurrentState, Is.TypeOf<GameplayState>());
            Assert.That(sweeps, Has.Count.EqualTo(1));
            Assert.That(sweeps[0].MouseFilter, Is.EqualTo(Control.MouseFilterMode.Ignore));
            Assert.That(sweeps[0].CanKeyboardFocus, Is.False);
            sweeps[0].Skip();
            Assert.That(sweeps[0].Visible, Is.False);
            Assert.That(initial.VisibleInTree, Is.False);
            Assert.That(Subscribers<LobbyGui>(CCVars.CMULobbySignal.Name), Is.Zero);
            Assert.That(Subscribers<LobbyGui>(CCVars.CMULobbyTerminal.Name), Is.Zero);
        });
        await Server.WaitPost(() =>
        {
            var ticker = Server.System<GameTicker>();
            ticker.RestartRound();
            ticker.PauseStart();
        });
        await Pair.RunTicksSync(12);
        await Client.WaitAssertion(() =>
        {
            state.OnStateChanged -= Capture;
            var fresh = ((LobbyState) state.CurrentState).Lobby!;
            Assert.That(sweeps, Has.Count.EqualTo(2));
            Assert.That(sweeps[0].Parent, Is.Null);
            Assert.That(fresh.FindControl<CmuDesktopBoot>("DesktopBoot").Active, Is.False);
            Assert.That(state.CurrentState, Is.Not.SameAs(before));
            Assert.That(fresh.VisibleInTree, Is.True);
            Assert.That(fresh.CharacterSetupState.Visible, Is.False);
            Assert.That(fresh.FindControl<Control>("EditorHeader").Visible, Is.False);
            Assert.That(fresh.ReadyButton.VisibleInTree, Is.True);
            Assert.That(fresh.RightSide.Visible, Is.True);
            Assert.That(fresh.FindControl<LineEdit>("OsInput").Text, Is.Empty);
            Assert.That(fresh.JoinRoundButton.Visible, Is.False);
            Assert.That(fresh.ObserveButton.Disabled, Is.True);
            Assert.That(cfg.GetCVar(CCVars.CMULobbySignal), Is.EqualTo(60));
            Assert.That(Subscribers<LobbyGui>(CCVars.CMULobbySignal.Name), Is.EqualTo(1));
            Assert.That(Subscribers<LobbyGui>(CCVars.CMULobbyTerminal.Name), Is.EqualTo(1));
        });
    }
}
