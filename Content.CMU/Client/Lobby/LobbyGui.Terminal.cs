using Content.Client.Audio;
using Content.Client.CMU14.Lobby;
using Robust.Client.UserInterface.Controls;
using Content.Client.CMU14.Interface;
using Content.Client.GameTicking.Managers;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Systems.EscapeMenu;
using Content.Client._RMC14.RMCPlaytimeStats;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private const float PlotGap = 16;
    private const float MinimumPlotWidth = 200;
    private const float PlotBottom = 82;
    private const float FooterAllowance = 101;

    private bool _showOrbit;
    private bool _artwork;
    private ContentAudioSystem? _music;
    private bool _restoreSidebar;
    private float _bootAge;
    private RMCPlaytimeStatsWindow? _records;
    private bool _terminal;
    private ClientGameTicker? _ticker;

    public event Action? OpenPersonnel;

    private void InitializeTerminal()
    {
        InitializeDesktop();
        SetupJournal();
        InitializeSurvey();
        Chat.RevealRequested += () =>
        {
            if (EditorHeader.Visible)
                ShowEditorChat(true, false);
            else
                TogglePanel(true);
        };
        MainContainer.OnResized += FitCredits;
        Credits.OnResized += UpdatePlot;
        RightSide.OnVisibilityChanged += _ => FitCredits();
        RightSide.OnResized += FitCredits;
        LeftSide.OnResized += UpdatePlot;
        EditorComms.OnPressed += _ => ShowEditorChat(!RightSide.Visible);
        LeftSideTop.OnResized += UpdatePlot;
        VoteContainer.OnResized += UpdatePlot;
        LobbyMessageLabel.OnResized += UpdatePlot;
        Lineup.OnVisibilityChanged += _ => UpdatePlot();
        OsPrev.OnPressed += _ => _music?.StepLobbyTrack(-1);
        OsNext.OnPressed += _ => _music?.StepLobbyTrack(1);
        OsAudio.OnPressed += _ => _cfg.SetCVar(CCVars.LobbyMusicEnabled, !_cfg.GetCVar(CCVars.LobbyMusicEnabled));
        BridgeBrief.OnPressed += _ => OpenTool("intel");
        OsInput.OnTextEntered += args => Navigate(args.Text);
        AttachCompletion(OsInput);
        TerminalMode.OnPressed += _ =>
        {
            _cfg.SetCVar(CCVars.CMULobbyTerminal, !_terminal);
        };
        SignalMode.OnPressed += _ =>
        {
            var strength = SignalStrength();
            _cfg.SetCVar(CCVars.CMULobbySignal, strength > 0.6f ? 60 : strength > 0 ? 0 : 100);
        };
        Lineup.ShowOrbit.OnPressed += _ =>
        {
            _showOrbit = true;
            _artwork = false;
            ApplyTerminal();
        };
        OrbitSwitch.OnPressed += _ =>
        {
            Glass.SwitchSignal();
            _showOrbit = !_showOrbit;
            _artwork = false;
            ApplyTerminal();
        };
        ResetOrbit.OnPressed += _ => Orbit.ResetView();
    }

    private void AttachCompletion(HistoryLineEdit editor)
    {
        string? previous = null;
        string[] options = [];
        var index = 0;
        editor.OnTabComplete += args =>
        {
            if (previous != args.Text)
            {
                options = CmuDeskCommands.Complete(args.Text, ProgramIds, _survey.AvailableLevels);
                index = 0;
            }
            if (options.Length == 0)
                return;
            previous = editor.Text = options[index++ % options.Length];
            editor.CursorPosition = previous.Length;
        };
    }

    // Navigation only. Never pass typed input through to the game's console.
    private void Navigate(string text)
    {
        var command = text.Trim().ToLowerInvariant();
        OsInput.Text = string.Empty;
        OsResponse.Text = string.Empty;
        if (Array.IndexOf(ProgramIds, command) >= 0)
        {
            RunProgram(command);
            return;
        }
        if (CmuDeskCommands.TryLevel(command, out var level))
        {
            OpenChart(level);
            return;
        }
        switch (command)
        {
            case "status":
            case "ship":
            case "brief":
                OpenTool("intel");
                break;
            case "crew":
                OpenTool("manifest");
                break;
            case "log":
                OpenTool("log");
                break;
            case "route":
                OpenChart(route: true);
                break;
            case "help":
                OpenTool("terminal");
                OsResponse.Text = Loc.GetString("cmu-os-complete");
                break;
            case "reboot":
                Home();
                if (Glass.Visible && Glass.Motion && VoteContainer.ChildCount == 0)
                    BeginTransit();
                else
                    OsResponse.Text = Loc.GetString("cmu-os-no-boot");
                break;
            case "profile":
                OpenPersonnel?.Invoke();
                break;
            case "chat":
                FocusComms();
                break;
            case "stats":
                OpenRecords();
                break;
            case "surface":
            case "map":
                OpenChart();
                break;
            case "calibrate":
            case "scan":
            case "orbit":
                _artwork = false;
                _showOrbit = true;
                ApplyTerminal();
                Home();
                if (command == "calibrate")
                    Orbit.Calibrate();
                else if (command == "scan")
                    Orbit.Rescan();
                else
                    Orbit.ResetView();
                break;
            default:
                CommandDenied("cmu-os-invalid");
                break;
        }
    }

    private void OpenChart(int? level = null, bool route = false)
    {
        if (_survey.Chart == null)
        {
            CommandDenied("cmu-survey-unavailable");
            return;
        }
        if (level.HasValue && !System.Linq.Enumerable.Contains(_survey.AvailableLevels, level.Value))
        {
            CommandDenied("cmu-os-no-level");
            return;
        }
        OpenSurvey();
        if (!_programs.TryGetValue(SurveyId, out var view))
            return;
        foreach (var child in view.Window.Body.Children)
        {
            if (child is CmuSurveyPanel panel)
                panel.NavigateChart(level, route);
        }
    }

    private void CommandDenied(string message)
    {
        var description = Loc.GetString(message);
        OsResponse.Text = description;
        // Only the localized reason enters the journal. Never record what the player typed.
        ReportText("ERR", description, "terminal", true, OsTone.Deny);
    }

    private void FocusComms()
    {
        TogglePanel(true);
        Chat.Focus();
    }

    private void OpenRecords()
    {
        if (_records is { IsOpen: true })
        {
            _records.MoveToFront();
            return;
        }
        _records = new RMCPlaytimeStatsWindow();
        _records.OpenCentered();
    }

    private void ShowEditorChat(bool open, bool focus = true)
    {
        RightSide.Visible = open;
        CharacterSetupState.Visible = !open;
        EditorComms.Text = Loc.GetString(open ? "cmu-os-personnel" : "cmu-os-comms");
        if (open && focus)
            Chat.Focus();
    }

    private void SetEditorLayout(bool editing)
    {
        if (editing)
            _restoreSidebar = RightSide.Visible;

        if (EditorHeader.Visible != editing)
            Glass.SwitchSignal();
        EditorHeader.Visible = editing;
        FitDesktop();
        ClockLayer.Visible = !editing;
        ExpandPanel.Visible = !editing && !_restoreSidebar;
        RightSide.Visible = !editing && _restoreSidebar;
        EditorComms.Text = Loc.GetString("cmu-os-comms");
    }

    private float SignalStrength() => CmuTransitConsole.SignalStrength(_cfg);

    private void ApplyTerminal()
    {
        _terminal = _cfg.GetCVar(CCVars.CMULobbyTerminal);
        Credits.Visible = !_terminal;
        TerminalMode.Text = Loc.GetString(_terminal ? "cmu-os-legacy" : "cmu-os-enable");
        SignalMode.Visible = _terminal;


        OsStatus.Text = Loc.GetString("cmu-os-online");
        TerminalShade.PanelOverride = new StyleBoxFlat { BackgroundColor = CrtTerminalPalette.Surface0 };
        var strength = SignalStrength();
        SignalMode.Text = Loc.GetString("cmu-os-strength", ("percent", (int)MathF.Round(strength * 100)));
        SignalMode.Disabled = !StyleNano.CrtUiEnabled || !_cfg.GetCVar(CCVars.CMUCrtMenuEffect)
            || _cfg.GetCVar(CCVars.CMUCrtEffectIntensity) <= 0;
        Orbit.Strength = strength;
        Orbit.Motion = !_cfg.GetCVar(CCVars.ReducedMotion);
        LobbyCrt.LocalIntensity = _terminal ? strength : null;
        Glass.Strength = strength;
        Glass.Motion = Orbit.Motion;
        Glass.Visible = _terminal && strength > 0;
        ChatScanlines.Visible = StyleNano.CrtUiEnabled && _cfg.GetCVar(CCVars.CMUChatCrtHaze)
            && (!_terminal || Glass.Visible && Glass.Motion);
        PaintDesktop();
        RefreshHum();
        UpdateDialogTheme();
    }

    private void OnIntensityChanged(float _) => ApplyTerminal();

    private void FitCredits()
    {
        // Long track and artwork names must wrap before the split reserves space for chat.
        var available = MainContainer.Width - (RightSide.Visible ? RightSide.Width : 0);
        LobbySong.MaxWidth = LobbyBackground.MaxWidth = MathF.Max(1, available - 32);
        Lineup.MaxWidth = MathF.Max(1, available - 10);
        UpdatePlot();
    }

    private void UpdatePlot()
    {
        // The desktop keeps credits inside Audio. A hidden control still has
        // its previous size when switching from the classic layout.
        // This is a separate, optional server announcement. Its empty frame must
        // not cover a program icon once the credits have moved out of the way.
        var message = LobbyMessageLabel.Parent!;
        var hasMessage = LobbyMessageLabel.Height > 0;
        message.Margin = _terminal ? default : new Thickness(0, 75);
        if (hasMessage || !_terminal)
            message.AddStyleClass(StyleNano.StyleClassCrtPanel);
        else
            message.RemoveStyleClass(StyleNano.StyleClassCrtPanel);
        var footer = _terminal ? (hasMessage ? message.Height + 10 : 10) : MathF.Max(FooterAllowance, Credits.Height + 24);
        var column = _terminal ? MathF.Max(MenuWidth, LeftSideTop.Width) : CmuPanelMetrics.LobbyActionColumnWidth;
        Content.Client.Voting.UI.VotePopup.FitInLobby(VoteContainer, _terminal && StyleNano.CrtUiEnabled, column,
            LeftSide.Height - LeftSideTop.Height - footer - 16);
        var inset = MathF.Max(column, VoteContainer.Width) + PlotGap;
        var compact = LeftSide.Width < column + PlotGap + MinimumPlotWidth || LeftSide.Height < 480;
        var available = Lineup.Visible;
        if (!available)
            _showOrbit = false;
        var orbit = _terminal && (_showOrbit || !available);
        // A wide vote can inflate LeftSide beyond the visible split and put ResetOrbit under chat.
        var visibleWidth = MainContainer.Width - (RightSide.Visible ? RightSide.Width : 0);
        var plotFits = MathF.Min(LeftSide.Width, visibleWidth) - inset >= MinimumPlotWidth;
        // Wrapped credits can grow when the title, language or typeface changes.
        var creditHeight = _terminal ? footer : MathF.Max(PlotBottom, Credits.Height - DevInfoBanner.Height + 8);
        OrbitPanel.Margin = new Thickness(inset, 0, 12, creditHeight);
        LineupHost.Visible = !orbit || compact || !plotFits;
        var freeHeight = LeftSide.Height - LeftSideTop.Height - VoteContainer.Height;
        var space = freeHeight - footer;
        Programs.Visible = orbit && space > 210 && (!available || (!compact && plotFits));
        Programs.SetHeight = Math.Clamp(space, 210, 628);
        FitProgramRows(space);
        TerminalShade.Visible = _terminal && !_artwork;
        Background.Visible = !TerminalShade.Visible;
        OrbitPanel.Visible = orbit && !compact && plotFits && !_artwork;
        TerminalBar.Visible = _terminal && orbit;
        Lineup.ShowOrbit.Visible = _terminal && available && !orbit && !compact && plotFits;
        OrbitSwitch.Visible = available && orbit && !compact && plotFits;
        OrbitSwitch.Text = Loc.GetString(orbit ? "cmu-os-formation" : "cmu-os-orbit");
    }

    private void UpdateTelemetry()
    {
        if (_ticker == null)
            return;

        MapName.Text = string.IsNullOrWhiteSpace(_ticker.CurrentMapName)
            ? Loc.GetString("cmu-os-standby")
            : _ticker.CurrentMapName;
        Orbit.MapTitle = MapName.Text ?? string.Empty;
        UpdateSurvey();
        MissionName.Text = _ticker.CurrentGamemodeTitle;
        BridgeBrief.Text = Caption("intel") + "   /   " + _ticker.CurrentGamemodeTitle + "    >>";
        BridgeBrief.ToolTip = MapName.Text;
        ObserveReport();
        RefreshBriefing();
        RefreshTool("manifest");
        UpdatePlot();
    }

    private void OnTrack(LobbySoundtrackChangedEvent _) => UpdateAudio(_cfg.GetCVar(CCVars.LobbyMusicEnabled));

    private void UpdateAudio(bool enabled)
    {
        OsAudio.Text = Loc.GetString(enabled ? "cmu-os-audio-on" : "cmu-os-audio-off");
        OsPrev.Disabled = OsNext.Disabled = !enabled || _music?.CanStepLobbyTrack != true;
        RefreshTool("audio");
    }

    private void BindTerminal()
    {
        // Robust reuses the screen across rounds. The previous editor and its owner are gone.
        SwitchState(LobbyGuiState.Default);
        TogglePanel(true);
        _showOrbit = false;
        _artwork = false;
        _bootAge = 0;
        OsInput.Text = string.Empty;
        OsResponse.Text = string.Empty;
        Orbit.ResetView();

        var entities = IoCManager.Resolve<IEntityManager>();
        _music = entities.System<ContentAudioSystem>();
        _music.LobbySoundtrackChanged += OnTrack;
        _cfg.OnValueChanged(CCVars.LobbyMusicEnabled, UpdateAudio, true);
        _ticker = entities.System<ClientGameTicker>();
        BindJournal();
        BindDeskSound(true);
        _ticker.InfoBlobUpdated += UpdateTelemetry;
        _ticker.RoundStatusUpdated += UpdateTelemetry;
        _ticker.LobbyStatusUpdated += UpdateTelemetry;
        _cfg.OnValueChanged(CCVars.ReducedMotion, OnMenuEffectChanged);
        _cfg.OnValueChanged(CCVars.CMULobbyTerminal, OnMenuEffectChanged);
        _cfg.OnValueChanged(CCVars.CMULobbySignal, OnSignalChanged);
        _cfg.OnValueChanged(CCVars.CMUCrtEffectIntensity, OnIntensityChanged);
        UpdateTelemetry();
        if (_cfg.GetCVar(CCVars.CMULobbyTerminal) && SignalStrength() > 0 && !_cfg.GetCVar(CCVars.ReducedMotion))
            BeginTransit();
        BindDialogTheme();
    }

    private void UnbindTerminal()
    {
        UnbindDialogTheme();
        BindDeskSound(false);
        UnbindJournal();
        _cfg.UnsubValueChanged(CCVars.LobbyMusicEnabled, UpdateAudio);
        if (_music != null)
        {
            _music.LobbySoundtrackChanged -= OnTrack;
            _music = null;
        }
        DesktopBoot.Skip();
        CloseTools();
        _survey.Update(new(), "", null);
        Orbit.SetSystem("", "");
        _records?.Close();
        _records = null;
        if (_ticker != null)
        {
            _ticker.InfoBlobUpdated -= UpdateTelemetry;
            _ticker.RoundStatusUpdated -= UpdateTelemetry;
            _ticker.LobbyStatusUpdated -= UpdateTelemetry;
            _ticker = null;
        }
        _cfg.UnsubValueChanged(CCVars.ReducedMotion, OnMenuEffectChanged);
        _cfg.UnsubValueChanged(CCVars.CMULobbyTerminal, OnMenuEffectChanged);
        _cfg.UnsubValueChanged(CCVars.CMULobbySignal, OnSignalChanged);
        _cfg.UnsubValueChanged(CCVars.CMUCrtEffectIntensity, OnIntensityChanged);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        var oldSecond = _second;
        DesktopTick();
        BootAudio();
        JournalTick(args.DeltaSeconds);
        if (oldSecond != _second)
        {
            ShowUnread();
            RefreshBriefing();
        }
        Orbit.Booting = DesktopBoot.Active;
        Reacquire.Visible = Orbit.CanScan && Orbit.Width >= 424;
        if (EditorHeader.Visible)
        {
            var status = _ticker?.IsGameStarted == true ? StationTime.Text : DockedClockButton.Text;
            if (EditorTime.Text != status)
                EditorTime.Text = status;
        }

        if (!_terminal || _bootAge >= 1f || !Programs.VisibleInTree)
            return;

        var old = _bootAge;
        _bootAge = _cfg.GetCVar(CCVars.ReducedMotion) || Orbit.Strength <= 0 ? 1 : _bootAge + args.DeltaSeconds;
        if (_bootAge >= 1)
            OsStatus.Text = Loc.GetString("cmu-os-online");
        else if (old == 0)
            OsStatus.Text = Loc.GetString("cmu-os-boot");
        else if (old < 0.5f && _bootAge >= 0.5f)
            OsStatus.Text = Loc.GetString("cmu-os-ready");
    }

    private void OnSignalChanged(int _) => ApplyTerminal();
}
