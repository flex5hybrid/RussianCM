using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Client.CMU14.Lobby;
using Content.Client.Message;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Systems.EscapeMenu;
using Content.Client.UserInterface.Systems.Guidebook;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared;
using Robust.Shared.IoC;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private static readonly ProtoId<ShaderPrototype> EmblemShader = "Greyscale";
    private static readonly string[] ProgramIds =
    [
        "home", "personnel", "deployment", "manifest", "armory", "intel",
        "comms", "archive", "directives", "syslog", "config", "terminal", "audio",
    ];
    private readonly Dictionary<string, (CmuDesktopWindow Window, Button Tab)> _programs = new();
    private Button _soundKey = default!;
    private string _song = "";
    private string _artist = "";
    private int _second = -1;
    private bool _wideDesk;
    private bool _isDocked;

    private static string Caption(string id) => Loc.GetString("cmu-desk-" + id);

    private void InitializeDesktop()
    {
        OsEmblem.ShaderOverride = IoCManager.Resolve<IPrototypeManager>().Index(EmblemShader).Instance();
        SetAnchorPreset(DesktopFrame, LayoutPreset.Wide);
        SetAnchorPreset(DesktopWindows, LayoutPreset.Wide);
        SetAnchorPreset(DesktopBoot, LayoutPreset.Wide);
        SetAnchorPreset(Glass, LayoutPreset.Wide);
        Glass.Boot = DesktopBoot;
        Glass.ChatSurface = ChatCrtScreen;
        Glass.DisplaySurface = LobbyCrtScreen;
        Glass.Workspace = DesktopWindows;
        OnResized += FitDesktop;
        DesktopWindows.OnResized += () =>
        {
            foreach (var app in _programs.Values)
                app.Window.Fit();
        };
        for (var i = 0; i < 12; i++)
        {
            if (i is 5 or 9)
                ProgramList.AddChild(new PanelContainer { StyleClasses = { "CrtDivider" }, MinHeight = 1, Margin = new Thickness(3, 3) });
            ProgramList.AddChild(MenuItem(i));
        }

        _soundKey = IconKey(12, "sound", () =>
        {
            _cfg.SetCVar(CCVars.CMULobbyKeyTones, !_cfg.GetCVar(CCVars.CMULobbyKeyTones));
            UpdateSoundKey();
        });
        IconKey(13, "full", () =>
        {
            var current = (WindowMode) _cfg.GetCVar(CVars.DisplayWindowMode);
            _cfg.SetCVar(CVars.DisplayWindowMode,
                (int) (current == WindowMode.Windowed ? WindowMode.Fullscreen : WindowMode.Windowed));
        });
        IconKey(14, "power", () => OpenTool("power"));
        RadioTitle.OnPressed += _ => OpenTool("audio");
        OsHome.OnPressed += _ => Home();
        OsDispatch.OnPressed += _ => OpenTool("intel");
        OsChatFocus.OnPressed += _ => FocusComms();
        Launcher.OnPressed += _ => OpenTool("programs");
        OsBrand.FontColorOverride = CrtTerminalPalette.Text;
        OsInput.AddStyleClass("CmuLobbyCode");
        OsResponse.AddStyleClass("CmuLobbyCode");
        BridgeRevision.AddStyleClass("CmuLobbyCode");
        EditorTime.AddStyleClass("CmuLobbyCode");
        ShipName.AddStyleClass("CmuLobbyStrong");
    }

    private Button IconKey(int icon, string title, Action action)
    {
        var button = new Button
        {
            ToolTip = Caption(title), MinHeight = 36, SetWidth = 46,
            StyleClasses = { StyleNano.StyleClassCrtCommandCell },
        };
        button.AddChild(new CmuOsIcon { Symbol = icon, SetSize = new Vector2(23), HorizontalAlignment = HAlignment.Center, VerticalAlignment = VAlignment.Center });
        button.OnPressed += _ =>
        {
            action();
            KeyTone();
        };
        TopSwitches.AddChild(button);
        return button;
    }

    private void UpdateSoundKey()
    {
        var enabled = _cfg.GetCVar(CCVars.CMULobbyKeyTones);
        _soundKey.Modulate = Color.White.WithAlpha(enabled ? 1f : 0.5f);
        _soundKey.ToolTip = Caption(enabled ? "sound-on" : "sound-off");
    }

    private void KeyTone() => PlayOsTone(OsTone.Key);

    private ContainerButton MenuItem(int index)
    {
        var id = ProgramIds[index];
        var button = new ContainerButton
        {
            Name = "App_" + id, HorizontalExpand = true, MinHeight = 31, ToolTip = Caption(id),
            StyleClasses = { StyleNano.StyleClassCrtCommandCell },
        };
        var title = new Label
        {
            Text = Caption(id), ClipText = true, VAlign = Label.VAlignMode.Center, MouseFilter = MouseFilterMode.Ignore,
            Margin = new Thickness(45, 0, 4, 0), StyleClasses = { "CmuLobbyStrong" },
        };
        button.AddChild(title);
        var glyph = new CmuOsIcon
        {
            Symbol = index, HorizontalAlignment = HAlignment.Left, VerticalAlignment = VAlignment.Center,
            Margin = new Thickness(6, 0, 0, 0),
        };
        button.AddChild(glyph);
        void Highlight(bool hovered)
        {
            button.StyleBoxOverride = new StyleBoxFlat
            {
                BackgroundColor = hovered ? CrtTerminalPalette.Text : Color.Transparent,
            };
            glyph.Tint = title.FontColorOverride = hovered ? CrtTerminalPalette.Void : CrtTerminalPalette.Text;
        }
        Highlight(false);
        button.OnMouseEntered += _ => Highlight(true);
        button.OnMouseExited += _ => Highlight(false);
        button.OnPressed += _ =>
        {
            RunProgram(id);
            KeyTone();
        };
        return button;
    }

    private void RunProgram(string id)
    {
        if (id != "programs" && _programs.ContainsKey("programs"))
            FoldTool("programs", true);
        switch (id)
        {
            case "home": Home(); break;
            case "personnel": OpenPersonnel?.Invoke(); break;
            case "deployment": OpenDossier(false); break;
            case "armory": OpenDossier(true); break;
            case "comms": FocusComms(); break;
            case "archive": OpenTool("archive"); break;
            case "directives": UserInterfaceManager.GetUIController<GuidebookUIController>().ToggleGuidebook(); break;
            case "syslog": UserInterfaceManager.GetUIController<ChangelogUIController>().OpenWindow(); break;
            case "config": UserInterfaceManager.GetUIController<OptionsUIController>().ToggleWindow(); break;
            case "terminal":
            case "manifest":
            case "audio":
            case "intel": OpenTool(id); break;
        }
    }

    private void Home()
    {
        foreach (var key in _programs.Keys)
            FoldTool(key, false);
        if (_artwork)
        {
            _artwork = false;
            ApplyTerminal();
        }
    }

    private void FoldTool(string id, bool close)
    {
        if (!_programs.TryGetValue(id, out var app) || !close && !app.Window.Visible)
            return;
        if (app.Window.Visible && DesktopWindows.VisibleInTree)
            PlayOsTone(close ? OsTone.Close : OsTone.Minimize);
        DesktopWindows.Hide(app.Window, close);
        if (close)
        {
            if (id == "log")
                _channel = "all";
            _programs.Remove(id);
        }
    }

    private void CloseTools()
    {
        DesktopWindows.EndSession();
        _programs.Clear();
    }

    private void OpenTool(string id)
    {
        if (!_terminal || EditorHeader.Visible || !DesktopWindows.CanShow(id))
            return;
        var existing = _programs.TryGetValue(id, out var app);
        if (!existing)
        {
            var size = id switch
            {
                SurveyId => new Vector2(1160, 744),
                "intel" => new Vector2(925, 675),
                "archive" => new Vector2(795, 590),
                "log" => new Vector2(720, 500),
                "power" => new Vector2(476, 186),
                "audio" => new Vector2(550, 546),
                "terminal" => new Vector2(710, 455),
                "programs" => new Vector2(366, 490),
                _ => new Vector2(640, 430),
            };
            var tab = new Button
            {
                Text = Caption(id), ToolTip = Caption(id) + "\n" + Loc.GetString("cmu-window-cycle"),
                ToggleMode = true, SetWidth = 136, MaxWidth = 158, ClipText = true,
                StyleClasses = { StyleNano.StyleClassCrtCommandCell },
            };
            var window = new CmuDesktopWindow(id, Caption(id), size, tab, () => OpenTool(id),
                () => FoldTool(id, false), () => FoldTool(id, true), id is SurveyId or "intel" or "archive");
            tab.OnPressed += _ =>
            {
                if (window.Visible && DesktopWindows.Active == window)
                    FoldTool(id, false);
                else
                    OpenTool(id);
            };
            TaskButtons.AddChild(tab);
            DesktopWindows.Attach(window);
            app = (window, tab);
            _programs.Add(id, app);
            BuildTool(id, window.Body);
        }
        if (!app.Window.Visible)
            PlayOsTone(existing ? OsTone.Restore : OsTone.Open);
        DesktopWindows.Show(app.Window, existing);
        if (id == "log" && existing && _channel != "all")
        {
            _channel = "all";
            RefreshTool(id);
        }
        ReadProgram(id);
        if (existing && id == "archive")
            app.Window.Body.Children.OfType<CmuServiceArchive>().FirstOrDefault()?.Reload();
        if (id == "intel")
            RefreshBriefing();
        if (id == "terminal")
            app.Window.Body.Children.OfType<LineEdit>().FirstOrDefault()?.GrabKeyboardFocus();
    }

    private void RefreshTool(string id)
    {
        if (!_programs.TryGetValue(id, out var app))
            return;
        var body = app.Window.Body;
        body.RemoveAllChildren();
        BuildTool(id, body);
    }

    private void BuildTool(string id, BoxContainer body)
    {
        void Line(string text, bool title = false)
        {
            var label = new Label
            {
                Text = text, ToolTip = text, ClipText = true, HorizontalExpand = true,
                StyleClasses = { title ? StyleNano.StyleClassCrtHeading : StyleNano.StyleClassCrtButtonLabel },
                FontColorOverride = title ? CrtTerminalPalette.TextBright : CrtTerminalPalette.Text,
            };
            var cache = IoCManager.Resolve<Robust.Client.ResourceManagement.IResourceCache>();
            label.FontOverride = title ? CmuLobbyFonts.Title(cache) :
                id == "terminal" ? CmuLobbyFonts.Code(cache) : CmuLobbyFonts.Body(cache);
            label.OnResized += () => label.Text = LobbyCaption.Fit(text, label.FontOverride!, label.Width, label.UIScale);
            body.AddChild(label);
        }
        Button Choice(string text, Action action)
        {
            var button = new Button { Text = text, MinHeight = 33, HorizontalExpand = true, StyleClasses = { StyleNano.StyleClassCrtCommandCell } };
            button.OnPressed += _ => action();
            body.AddChild(button);
            return button;
        }
        switch (id)
        {
            case SurveyId:
                body.AddChild(new CmuSurveyPanel(_survey, TrackPin, () => PlayOsTone(OsTone.Point)));
                break;
            case "programs":
                if (_survey.Chart != null)
                    Choice(Caption(SurveyId), () =>
                    {
                        FoldTool("programs", true);
                        OpenSurvey();
                    });
                Choice(Caption("log"), () =>
                {
                    FoldTool("programs", true);
                    OpenTool("log");
                });
                for (var i = 0; i < 12; i++)
                    body.AddChild(MenuItem(i));
                Choice(Caption("audio"), () => OpenTool("audio"));
                break;
            case "archive":
                body.AddChild(new CmuServiceArchive(OpenRecords, KeyTone));
                break;
            case "intel":
                BuildBriefing(body);
                break;
            case "log":
                BuildJournal(body);
                break;
            case "manifest":
                Line(ServerInfo.PlayersLabel.Text ?? "", true);
                if (_ticker == null || _ticker.LobbyLineup.Count == 0)
                    Line(Caption("empty"));
                else
                {
                    var n = 0;
                    foreach (var entry in _ticker.LobbyLineup)
                        Line($"{++n:00}   /   {entry.Name}     {entry.SectionName}");
                }
                break;
            case "audio":
                Line(_song.Length > 0 ? _song : Loc.GetString("lobby-state-song-no-song-text"), true);
                Line(_artist);
                Choice(Loc.GetString("cmu-os-prev"), () => _music?.StepLobbyTrack(-1)).Disabled = OsPrev.Disabled;
                Choice(OsAudio.Text ?? "", () => _cfg.SetCVar(CCVars.LobbyMusicEnabled, !_cfg.GetCVar(CCVars.LobbyMusicEnabled)));
                Choice(Loc.GetString("cmu-os-next"), () => _music?.StepLobbyTrack(1)).Disabled = OsNext.Disabled;
                var gain = new Label { StyleClasses = { StyleNano.StyleClassCrtHeadingSmall } };
                body.AddChild(gain);
                var volume = new Slider
                {
                    MinValue = 0, MaxValue = 1, Value = _cfg.GetCVar(CCVars.LobbyMusicVolume),
                    MinHeight = 24, ToolTip = Caption("volume"),
                    BackgroundStyleBoxOverride = new StyleBoxFlat { BackgroundColor = CrtTerminalPalette.Surface2 },
                    FillStyleBoxOverride = new StyleBoxFlat { BackgroundColor = CrtTerminalPalette.TextDim },
                    GrabberStyleBoxOverride = new StyleBoxFlat
                    {
                        BackgroundColor = CrtTerminalPalette.TextBright,
                        ContentMarginLeftOverride = 4, ContentMarginRightOverride = 4,
                    },
                    ForegroundStyleBoxOverride = new StyleBoxFlat
                    {
                        BackgroundColor = Color.Transparent, BorderThickness = new Thickness(1), BorderColor = CrtTerminalPalette.Text,
                    },
                };
                void GainLabel() => gain.Text = Caption("volume") + $"    /    {MathF.Round(volume.Value * 100)}%";
                GainLabel();
                volume.OnValueChanged += args =>
                {
                    GainLabel();
                    _cfg.SetCVar(CCVars.LobbyMusicVolume, args.Value);
                };
                body.AddChild(volume);
                AddToneControls(body, volume);
                // Keep the original links, including the optional server bug tracker.
                body.AddChild(new Content.Client.Info.DevInfoBanner());
                body.AddChild(new RichTextLabel { Text = LobbyBackground.Text, HorizontalExpand = true });
                break;
            case "terminal":
                Line(Caption("revision"), true);
                Line("home    personnel    deployment    armory    manifest");
                Line("intel   comms    archive    directives    syslog");
                Line("config   audio   map   scan   surface   calibrate   help");
                Line("status   orbit   map z-1   route   ship   crew");
                Line("brief    log     stats    reboot");
                Line(Loc.GetString("cmu-os-complete"));
                var command = new HistoryLineEdit
                {
                    PlaceHolder = Loc.GetString("cmu-os-prompt"), MinHeight = 35,
                    StyleClasses = { "CmuLobbyCode" },
                };
                AttachCompletion(command);
                var reply = new Label { ClipText = true, StyleClasses = { "CmuLobbyCode" } };
                command.OnTextEntered += args =>
                {
                    Navigate(args.Text);
                    reply.Text = OsResponse.Text;
                    command.Text = "";
                };
                body.AddChild(command);
                body.AddChild(reply);
                break;
            case "power":
                Line(Caption("disconnect"), true);
                Choice(Loc.GetString("ui-lobby-leave-button"), () => _consoleHost.ExecuteCommand("disconnect"));
                Choice(Caption("back"), () => FoldTool(id, true));
                break;
        }
    }

    private static void Move(Control child, Control container, int? position = null)
    {
        if (child.Parent == container)
            return;
        child.Orphan();
        container.AddChild(child);
        if (position != null)
            child.SetPositionInParent(position.Value);
    }

    public void FitDesktop()
    {
        var desk = _terminal && DefaultState.Visible;
        _wideDesk = desk && Width >= 1180 && Height >= 730;
        JoinRoundButton.Text = Loc.GetString(desk && !_wideDesk ? "cmu-join-compact" : "cmu-lobby-join-round");
        var pad = _wideDesk ? 22 : 10;
        DesktopFrame.Visible = DesktopWindows.Visible = desk;
        DesktopFrame.Margin = new Thickness(pad, _wideDesk ? 16 : 7);
        SystemRim.SetHeight = _wideDesk ? 68 : 48;
        ConnectionLight.Visible = Width >= 1260;
        LocalTime.Visible = Width >= 970;
        TerminalHint.Visible = Width >= 1450 && _programs.Count < 4;
        OsDispatch.Visible = Width >= 1200;
        var top = _wideDesk ? 99 : 62;
        var bottom = _wideDesk ? 156 : 125;
        ActionRim.SetHeight = _wideDesk ? 92 : 76;
        MainContainer.Margin = desk ? new Thickness(pad, top, pad, bottom) : new Thickness(10);
        DesktopWindows.Margin = new Thickness(pad, top, pad, bottom);
        ServerLine.Visible = !desk;
        BridgeBrief.Visible = desk;
        ServerInfoScreen.Visible = !desk;
        var requested = _cfg.GetCVar(CCVars.ServerLobbyRightPanelWidth);
        RightSide.SetWidth = desk && requested == CCVars.ServerLobbyRightPanelWidth.DefaultValue
            ? Math.Clamp(MathF.Round(Width * 0.28f), 470, requested) : requested;
        CharacterPreview.SetDesktop(desk);
        FitTrackName();
        ServerInfo.StatsColumn.Visible = !desk;
        CommsBand.Visible = desk;
        if (_isDocked != desk)
        {
            _isDocked = desk;
            if (desk)
            {
                Move(ObserveSlot, FooterActions);
                Move(ReadySlot, FooterActions);
                Move(SignalMode, TopSwitches, 0);
                Move(TerminalMode, TopSwitches, 1);
            }
            else
            {
                Move(ReadySlot, ActionButtons, 1);
                Move(ObserveSlot, ActionButtons);
                Move(SignalMode, ServerLine);
                Move(TerminalMode, ServerLine);
                Home();
            }
        }
        ActionRule.Visible = !desk;
        var keyWidth = Width >= 1200 ? 220 : 165;
        ReadySlot.SetWidth = ObserveSlot.SetWidth = desk ? keyWidth : float.NaN;
        ObserveButton.MinHeight = desk ? 46 : CmuPanelMetrics.RowCompact;
        SignalMode.MinHeight = TerminalMode.MinHeight = desk ? 36 : 0;
        Programs.SetWidth = LeftSideTop.SetWidth = ActionStack.MinWidth = desk ? MenuWidth : CmuPanelMetrics.LobbyActionColumnWidth;
        PositionBalanceRatingContainer();
        FitBoot();
        UpdatePlot();
    }

    private void FitProgramRows(float space)
    {
        InlineCommand.Visible = OsResponse.Visible = space >= 580;
        const int audioAndChrome = 136;
        const int rows = 12;
        const int minRowHeight = 20;
        RadioTitle.Visible = AudioControls.Visible = space >= audioAndChrome + rows * minRowHeight;
        OsStatus.Margin = new Thickness(7, space < 330 ? 2 : 5);
        var compact = space < 580;
        ProgramList.SeparationOverride = compact ? 0 : 2;
        var height = compact
            ? Math.Clamp(MathF.Floor((space - (RadioTitle.Visible ? audioAndChrome : 60)) / rows), minRowHeight, 31)
            : 31;
        foreach (var row in ProgramList.Children)
        {
            if (row is not ContainerButton button)
            {
                row.Margin = new Thickness(3, compact ? 1 : 3);
                continue;
            }
            button.MinHeight = height;
            button.SetHeight = height;
            foreach (var child in button.Children)
            {
                if (child is CmuOsIcon icon)
                    icon.MinSize = new Vector2(MathF.Min(height - 5, 24));
            }
        }
    }

    private float MenuWidth => Width >= 1660 ? 324 : 278;

    private void PaintDesktop()
    {
        PaintWatch();
        OrbitBand.PanelOverride = ProgramBand.PanelOverride = CommsBand.PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = CrtTerminalPalette.Surface2,
            BorderColor = CrtTerminalPalette.Line, BorderThickness = new Thickness(0, 0, 0, 1),
        };
        var panel = _terminal ? new StyleBoxFlat
        {
            BorderColor = CrtTerminalPalette.TextDim, BorderThickness = new Thickness(1),
            BackgroundColor = CrtTerminalPalette.Surface0,
            ContentMarginLeftOverride = 9, ContentMarginRightOverride = 9,
            ContentMarginTopOverride = 7, ContentMarginBottomOverride = 7,
        } : null;
        OrbitPanel.PanelOverride = Programs.PanelOverride = panel;
        foreach (var item in _programs.Values)
            item.Window.Recolor();
        UpdateSoundKey();
        FitDesktop();
    }

    private void FitBoot()
    {
        if (!DesktopBoot.Active)
            return;
        if (!Glass.Motion || !Glass.Visible)
        {
            DesktopBoot.Skip();
            return;
        }

        // An active ballot can arrive before the first arrange. Zero dimensions
        // mean "not measured", not a compact monitor. Reserve the column up front.
        var voting = VoteContainer.ChildCount > 0;
        var pad = _wideDesk ? 22 : 10;
        var inset = MathF.Max(MenuWidth, VoteContainer.Width) + pad + PlotGap;
        if (voting && Width > 0 && Height > 0 && (Width - inset - pad < 560 || Height < 560))
            DesktopBoot.Skip();
        else
            DesktopBoot.Margin = voting ? new Thickness(inset, _wideDesk ? 99 : 62, pad, _wideDesk ? 156 : 125) : default;
    }

    private void DesktopTick()
    {
        if (!_terminal || !DefaultState.Visible)
        {
            DesktopBoot.Skip();
            return;
        }
        var space = Dock.Width - OsHome.Width - Launcher.Width - 43;
        if (TerminalHint.Visible)
            space -= TerminalHint.Width;
        DesktopWindows.Sync(Glass.Motion && Glass.Visible ? Glass.Strength : 0, space);
        FitBoot();
        var now = DateTime.Now;
        if (now.Second != _second)
        {
            _second = now.Second;
            LocalTime.Text = now.ToString("HH:mm:ss");
            if (_lastCountdown is not (> 0 and <= 10))
                ConnectionLight.FontColorOverride = Glass.Motion && Glass.Visible && now.Second % 2 == 0
                    ? CrtTerminalPalette.TextDim : CrtTerminalPalette.Text;
            TerminalHint.Visible = Width >= 1450 && _programs.Count < 4;
        }
        if (BridgeName.Text != ServerName.Text)
            BridgeName.Text = ServerName.Text;
        if (CrewCount.Text != ServerInfo.PlayersLabel.Text)
        {
            CrewCount.Text = ServerInfo.PlayersLabel.Text;
            CrewCount.ToolTip = CrewCount.Text;
        }
        ElapsedTime.Visible = !RoundClock.Visible;
        if (ElapsedTime.Visible && ElapsedTime.Text != StationTime.Text)
            ElapsedTime.Text = StationTime.Text;
    }

    private void FitTrackName()
    {
        var font = RadioTitle.Label.FontOverride ??= CmuLobbyFonts.Strong(
            IoCManager.Resolve<Robust.Client.ResourceManagement.IResourceCache>());
        RadioTitle.Text = _song.Length == 0 ? Caption("audio") :
            "FM  /  " + LobbyCaption.Fit(_song, font, MenuWidth - 112, UIScale);
    }

    public void SetRadioTrack(string title, string artist)
    {
        _song = title;
        _artist = artist;
        FitTrackName();
        RadioTitle.ClipText = true;
        RadioTitle.ToolTip = title + "   /   " + artist;
        RefreshTool("audio");
    }
}
