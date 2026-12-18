using System.Linq;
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
        ConnectionLight.Text = Caption("connected");
        BridgeRevision.Text = Caption("revision");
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
    }

    private void Report(string source, string key, string target, bool notify = true,
        string? value = null, OsTone? tone = OsTone.Notice, int? ballot = null)
    {
        var text = Loc.GetString("cmu-event-" + key);
        if (!string.IsNullOrWhiteSpace(value))
            text += "  /  " + value;
        var alert = notify && _terminal && (!_programs.TryGetValue("log", out var log) || !log.Window.Visible);
        var entry = _journal.Record(source, text, target, alert, ballot);
        if (alert)
        {
            _notice = entry;
            _noticeTime = 4.5f;
            AlertStrip.Text = source + "   >>   " + text;
            AlertStrip.ToolTip = text;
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
                BridgeRevision.Text = Caption("revision");
                ConnectionLight.FontColorOverride = Ink.Text;
            }
            _lastCountdown = left;
        }
        _noticeTime = Math.Max(0, _noticeTime - seconds);
        AlertStrip.Visible = _notice is { Unread: true } && _noticeTime > 0 && _terminal && !DesktopBoot.Active;
        BridgeName.Visible = !AlertStrip.Visible;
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
                    OpenTool("log");
                break;
            case "comms": Home(); RunProgram(target); break;
            case "map":
                if (_survey.Chart != null)
                    OpenSurvey();
                else
                    OpenTool("intel");
                break;
            case "ship": OpenTool("intel"); break;
            default: RunProgram(target); break;
        }
    }

    private void BuildJournal(BoxContainer body)
    {
        foreach (var entry in _journal.Items)
        {
            var row = new Button
            {
                MinHeight = 31, ClipText = true, TextAlign = Label.AlignMode.Left,
                Text = $"{entry.Time}   {entry.Source,-5}   {entry.Text}", ToolTip = entry.Text,
                StyleClasses = { StyleNano.StyleClassCrtCommandCell },
            };
            row.Label.FontColorOverride = entry.Unread ? Ink.Caution : Ink.Text;
            row.OnPressed += _ => FollowNotice(entry);
            body.AddChild(row);
        }
    }
}
