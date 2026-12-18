using System.Linq;
using Content.Client._RMC14.LinkAccount;
using Robust.Client.Graphics;
using Robust.Shared.Maths;
using Content.Client.Administration.Systems;
using Content.Client.CMU14.Lobby;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Systems.Bwoink;
using Content.Client.Voting.UI;
using Content.Shared.Administration;
using Content.Shared.CMU14.Lobby;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Client.Player;
using Robust.Shared.Prototypes;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private readonly CmuLobbyJournal _journal = new();
    private readonly Button _inbox = new()
    {
        StyleClasses = { StyleNano.StyleClassCrtCommandCell }, MinHeight = 36, MinWidth = 66,
    };
    private CmuLobbyJournal.Entry? _notice;
    private float _noticeTime;
    private string _channel = "all";
    private CmuWatchPhase? _phase;
    private LinkAccountManager? _account;
    private bool _linked;
    private int? _lastCountdown;
    private BwoinkSystem? _bwoink;
    private bool? _lastReady;
    private bool _lastStarted;
    private LobbyOrbitInfo? _lastReport;
    private string _lastMode = "";
    private HashSet<ProtoId<JobPrototype>>? _previousJobs;

    private void SetupJournal()
    {
        _inbox.ToolTip = Caption("log");
        AlertStrip.Label.Align = Label.AlignMode.Left;
        _inbox.OnPressed += _ => OpenTool("log");
        TopSwitches.AddChild(_inbox);
        AlertStrip.OnPressed += _ =>
        {
            if (_notice != null)
                FollowNotice(_notice);
        };
        VoteContainer.OnChildAdded += child =>
        {
            if (_ticker != null && child is VotePopup popup)
                Report("VOTE", "vote", "ballot", value: $"#{popup.LobbyBallotId}", tone: OsTone.Vote,
                    ballot: popup.LobbyBallotId);
        };
    }

    private void BindJournal()
    {
        _journal.Reset();
        _notice = null;
        _noticeTime = 0;
        _lastReady = null;
        _lastMode = "";
        _lastReport = null;
        _lastCountdown = null;
        _phase = null;
        _channel = "all";
        _account = IoCManager.Resolve<LinkAccountManager>();
        _linked = _account.Linked;
        _account.Updated += AccountChanged;
        ConnectionLight.Text = Caption("connected");
        BridgeRevision.Text = OperatorLine();
        _previousJobs = null;
        _bwoink = IoCManager.Resolve<IEntityManager>().System<BwoinkSystem>();
        _bwoink.OnBwoinkTextMessageRecieved += OnHelpReceived;
        _ticker!.LobbyJobsAvailableUpdated += JobsChanged;
        Report("NET", "connected", "intel", false);
        Report("COM", "link", "comms", false);
    }

    private void UnbindJournal()
    {
        if (_bwoink != null)
            _bwoink.OnBwoinkTextMessageRecieved -= OnHelpReceived;
        _bwoink = null;
        if (_account != null)
            _account.Updated -= AccountChanged;
        _account = null;
        _phase = null;
        Glass.CautionLight = 0;
        if (_ticker != null)
            _ticker.LobbyJobsAvailableUpdated -= JobsChanged;
        AlertStrip.Visible = false;
        BridgeName.Visible = true;
        _journal.Reset();
        _notice = null;
        _previousJobs = null;
        OsInput.ClearHistory();
    }

    private void OnHelpReceived(object? sender, SharedBwoinkSystem.BwoinkTextMessage message)
    {
        var local = IoCManager.Resolve<IPlayerManager>().LocalSession;
        // Staff can receive other players' tickets too. Never mirror those or message bodies.
        if (local != null && message.UserId == local.UserId && message.TrueSender != local.UserId)
            Report("COM", "help", "ahelp", tone: null);
    }

    private void JobsChanged(IReadOnlyDictionary<NetEntity, Dictionary<ProtoId<JobPrototype>, int?>> stations)
    {
        var available = stations.Values.SelectMany(s => s).Where(j => j.Value is null or > 0)
            .Select(j => j.Key).ToHashSet();
        var previous = _previousJobs;
        _previousJobs = available;
        if (previous == null || _ticker?.IsGameStarted != true || ActiveProfile() is not { } profile)
            return;
        var priorities = profile.GetJobPrioritiesForGamemode(PresetId(_ticker.CurrentGamemodeTitle));
        if (priorities.Any(job => job.Value != JobPriority.Never && previous.Contains(job.Key) && !available.Contains(job.Key)))
            Report("OPS", "vacancy", "join");
        else if (priorities.Any(job => job.Value != JobPriority.Never && !previous.Contains(job.Key) && available.Contains(job.Key)))
            Report("OPS", "access", "join", tone: OsTone.Confirm);
    }

    private void Report(string source, string key, string target, bool notify = true,
        string? value = null, OsTone? tone = OsTone.Notice, int? ballot = null)
    {
        var text = Loc.GetString("cmu-event-" + key);
        if (!string.IsNullOrWhiteSpace(value))
            text += "  /  " + value;
        ReportText(source, text, target, notify, tone, ballot);
    }

    private void ReportText(string source, string text, string target, bool notify, OsTone? tone, int? ballot = null)
    {
        var alert = notify && _terminal && (_channel != "all" || !_programs.TryGetValue("log", out var log) ||
            !log.Window.VisibleInTree || DesktopWindows.Active != log.Window);
        var entry = _journal.Record(source, text, target, alert, ballot);
        if (alert)
        {
            _notice = entry;
            _noticeTime = 4.5f;
            AlertStrip.Text = source + "   >>   " + text;
            AlertStrip.ToolTip = text;
            AlertStrip.Label.FontColorOverride = entry.Highlight ? Ink.Caution : Ink.TextBright;
            if (tone != null)
                PlayOsTone(tone.Value);
        }
        RefreshTool("log");
        ShowUnread();
    }

    private void ObserveReport()
    {
        if (_ticker == null)
            return;
        var info = _ticker.LobbyOrbit;
        var previous = _lastReport;
        var changed = previous != null;
        if (info.MapId != previous?.MapId && info.MapId != null)
            Report("NAV", "map", "map", changed, info.MapId);
        if ((info.Govfor.ShipId, info.Opfor.ShipId) != (previous?.Govfor.ShipId, previous?.Opfor.ShipId))
        {
            var ships = new[] { info.Govfor.ShipName, info.Opfor.ShipName };
            Report("NAV", "ship", "ship", changed, string.Join(" / ", ships.Where(n => !string.IsNullOrEmpty(n)).Distinct()));
        }
        if (info.Govfor.PlatoonId != previous?.Govfor.PlatoonId || info.Opfor.PlatoonId != previous?.Opfor.PlatoonId)
            Report("OPS", "sides", "intel", changed,
                $"{CmuSurveyModel.Unit(info.Govfor)} / {CmuSurveyModel.Unit(info.Opfor)}");
        if (!string.IsNullOrWhiteSpace(_ticker.CurrentGamemodeTitle) && _lastMode != _ticker.CurrentGamemodeTitle)
            Report("OPS", "mode", "intel", _lastMode.Length > 0, _ticker.CurrentGamemodeTitle);
        if (_lastReady != _ticker.AreWeReady && !_ticker.IsGameStarted)
            Report("CREW", _ticker.AreWeReady ? "ready" : "standby", "intel", _lastReady.HasValue,
                tone: _ticker.AreWeReady ? OsTone.Confirm : OsTone.Notice);
        if (_ticker.IsGameStarted && !_lastStarted && changed)
            Report("OPS", "started", "join");
        _lastReady = _ticker.AreWeReady;
        _lastStarted = _ticker.IsGameStarted;
        _lastMode = _ticker.CurrentGamemodeTitle ?? "";
        _lastReport = info;
    }

    private void ShowUnread()
    {
        var count = _journal.Unread;
        _inbox.Text = count == 0 ? Caption("inbox") : $"{Caption("inbox")} {count}";
        _inbox.Label.FontColorOverride = count > 0 ? Ink.Caution : Ink.Text;
        foreach (var (key, app) in _programs)
        {
            var pending = _journal.Items.Any(e => e.Unread && (e.Target == key || key == "log"));
            app.Tab.Label.FontColorOverride = pending && !app.Window.Visible
                ? Glass.Motion && Glass.Visible && _second % 2 == 0 ? Ink.TextBright : Ink.Caution
                : null;
        }
    }

    private void JournalTick(float seconds)
    {
        if (_ticker == null)
            return;

        var left = _terminal ? LobbyCountdownSeconds() : null;
        WatchTick(left);
        if (left != _lastCountdown)
        {
            if (left is > 0 and <= 10)
            {
                if (_lastCountdown is null or > 10)
                {
                    Report("OPS", "launch", "intel");
                    if (Orbit.VisibleInTree && Orbit.Motion && Orbit.Strength > 0 && Orbit.Pointer == null &&
                        (_survey.OrbitPin ?? _survey.Base(true) ?? _survey.Base(false)) is { } target)
                        Orbit.AimAt(target);
                }
                // Use the last seconds already granted by the ticker. Only report
                // known data, never an unconfirmed role or an actual deployment.
                BridgeRevision.Text = left switch
                {
                    >= 8 => Loc.GetString("cmu-deployment-area", ("map", _survey.Title)),
                    >= 4 => Loc.GetString(_ticker.AreWeReady ? "cmu-deployment-ready" : "cmu-deployment-wait"),
                    _ => Loc.GetString("cmu-deployment-signal"),
                };
                ConnectionLight.Text = $"T − {left:00}";
                ConnectionLight.FontColorOverride = Glass.Motion && Glass.Visible && left % 2 == 0
                    ? Ink.TextBright : Ink.Caution;
                if (left <= 3)
                    PlayOsTone(OsTone.Key);
            }
            else
            {
                ConnectionLight.Text = Caption("connected");
                BridgeRevision.Text = OperatorLine();
                ConnectionLight.FontColorOverride = Ink.Text;
            }
            _lastCountdown = left;
        }
        _noticeTime = Math.Max(0, _noticeTime - seconds);
        AlertStrip.Visible = _notice is { Unread: true } && _noticeTime > 0 && _terminal && !DesktopBoot.Active;
        BridgeName.Visible = !AlertStrip.Visible;
    }

    private void WatchTick(int? left)
    {
        if (!_terminal || _ticker == null)
        {
            Glass.CautionLight = 0;
            _phase = null;
            return;
        }

        var loading = !_ticker.MapsLoaded && _ticker.StartTime - _deploymentTiming.CurTime <= _ticker.PreloadTime;
        var next = CmuWatchPanel.Resolve(_ticker.IsGameStarted, _ticker.Paused, loading,
            VoteContainer.ChildCount != 0, left, _ticker.AreWeReady);
        var alert = next is CmuWatchPhase.Check or CmuWatchPhase.Launch;
        var glow = alert && !EditorHeader.Visible ? next == CmuWatchPhase.Launch ? 1f : 0.48f : 0f;
        Glass.CautionLight = glow;
        WatchPanel.ClockOverhang = RoundClock.Visible ? Math.Max(0, (RoundClock.Width - ClockBerth.Width) / 2) : 0;
        WatchPanel.Set(next, left, Glass.Motion && Glass.Visible ? Glass.Strength : 0);
        if (_phase == next)
            return;
        if (_phase != null && !_ticker.IsGameStarted && _phase != CmuWatchPhase.Live)
        {
            if (next == CmuWatchPhase.Hold)
                Report("OPS", "hold", "intel", tone: null);
            else if (next == CmuWatchPhase.Check && _phase != CmuWatchPhase.Launch)
                Report("OPS", "watch", "intel");
            else if (_phase == CmuWatchPhase.Hold && left > 30)
                Report("OPS", "resumed", "intel");
        }
        _phase = next;
        PaintWatch();
    }

    private void PaintWatch()
    {
        var warning = _phase is CmuWatchPhase.Launch or CmuWatchPhase.Check;
        var edge = warning ? Ink.Caution : Ink.TextDim;
        var rail = new StyleBoxFlat
        {
            BackgroundColor = Ink.Surface0,
            BorderColor = edge,
            BorderThickness = new Thickness(0, 2, 0, 2),
        };
        SystemRim.PanelOverride = ActionRim.PanelOverride = rail;
        OsEmblem.Modulate = warning ? Ink.Caution : Ink.TextBright;
    }

    private string OperatorLine()
    {
        var name = IoCManager.Resolve<IPlayerManager>().LocalSession?.Name;
        return string.IsNullOrWhiteSpace(name) ? Caption("revision") : Loc.GetString("cmu-watch-user", ("name", name));
    }

    private void AccountChanged()
    {
        if (_account == null || _account.Linked == _linked)
            return;
        _linked = _account.Linked;
        Report("CREW", _linked ? "linked" : "unlinked", "archive", tone: OsTone.Confirm);
    }

    private void ReadProgram(string id)
    {
        _journal.Read(id == "log" ? null : id);
        if (id == SurveyId)
            _journal.Read("map");
        if (id == "intel")
            _journal.Read("ship");
        ShowUnread();
    }

    private void FollowNotice(CmuLobbyJournal.Entry entry)
    {
        var target = entry.Target;
        ReadProgram(target);
        switch (target)
        {
            case "ahelp": UserInterfaceManager.GetUIController<AHelpUIController>().Open(); break;
            case "join":
                if (_ticker?.IsGameStarted == true)
                    RequestBriefJoin?.Invoke();
                else
                    OpenTool("intel");
                break;
            case "ballot":
                if (VoteContainer.Children.OfType<VotePopup>().FirstOrDefault(
                        vote => vote.LobbyBallotId == entry.Ballot) is { } popup)
                {
                    Home();
                    popup.RevealInLobby();
                }
                else
                {
                    var message = Loc.GetString("cmu-event-offline");
                    var notice = message + $"   /   #{entry.Ballot}";
                    if (!_journal.Items.Any(item => item.Target == "log" && item.Text == notice))
                        ReportText("VOTE", notice, "log", false, null);
                    OpenTool("log");
                }
                break;
            case "comms": Home(); RunProgram(target); break;
            case "map":
                if (_survey.Chart != null)
                    OpenSurvey();
                else
                    OpenTool("intel");
                break;
            case "ship": OpenTool("intel"); break;
            case "log": OpenTool("log"); break;
            default: RunProgram(target); break;
        }
    }

    private void BuildJournal(BoxContainer body)
    {
        var channels = new BoxContainer { SeparationOverride = 5, HorizontalExpand = true };
        body.AddChild(channels);
        foreach (var channel in new[] { "all", "fleet", "nav", "comms", "alerts" })
        {
            var filter = new Button
            {
                Name = "Channel_" + channel,
                Text = Loc.GetString("cmu-watch-" + channel),
                ToggleMode = true, Pressed = _channel == channel, MinHeight = 32, ClipText = true,
                HorizontalExpand = true, StyleClasses = { StyleNano.StyleClassCrtCommandCell },
            };
            filter.ToolTip = filter.Text;
            filter.OnPressed += _ =>
            {
                _channel = channel;
                KeyTone();
                RefreshTool("log");
            };
            channels.AddChild(filter);
        }
        var records = _journal.Items.Where(entry => entry.InChannel(_channel)).ToArray();
        body.AddChild(new Label
        {
            Text = $"{Loc.GetString("cmu-watch-messages")}   /   {records.Length:00}   /   {_journal.Items.Count:00}",
            StyleClasses = { "CmuLobbyCode" }, FontColorOverride = Ink.TextDim, ClipText = true,
        });
        if (records.Length == 0)
            body.AddChild(new Label { Text = Loc.GetString("cmu-watch-filter-empty"), ClipText = true });

        foreach (var entry in records)
        {
            var row = new Button
            {
                MinHeight = 31, ClipText = true, TextAlign = Label.AlignMode.Left,
                Text = $"{entry.Time}   {entry.Source,-5}   {entry.Text}", ToolTip = entry.Text,
                StyleClasses = { StyleNano.StyleClassCrtCommandCell },
            };
            row.Label.AddStyleClass("CmuLobbyCode");
            row.Label.Align = Label.AlignMode.Left;
            row.Label.FontColorOverride = entry.Highlight ? Ink.Caution : entry.Unread ? Ink.TextBright : Ink.Text;
            row.OnPressed += _ => FollowNotice(entry);
            body.AddChild(row);
        }
    }
}
