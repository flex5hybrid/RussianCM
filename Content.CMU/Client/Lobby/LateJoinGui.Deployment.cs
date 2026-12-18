using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Lobby;
using Content.Client.CMU14.Yautja.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Stylesheets;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.LateJoin;

public sealed partial class LateJoinGui
{
    internal event Action? FactionsRequested;

    private enum ShowJobs { All, Open, Full, Locked }
    private readonly Dictionary<NetEntity, string> _stationLabels = new();
    private readonly Dictionary<NetEntity, ProtoId<JobWeightPrototype>?> _stationWeights = new();
    private readonly HashSet<NetEntity> _folded = new();
    private readonly List<Assignment> _assignments = new();
    private sealed record Assignment(NetEntity Station, BoxContainer Category, JobButton Button,
        Label Capacity, string Keywords);

    private readonly LineEdit _query = new()
    {
        Name = "DeploymentSearch",
        HorizontalExpand = true,
        PlaceHolder = Loc.GetString("cmu-join-search"),
        ToolTip = Loc.GetString("cmu-join-search-tip"),
        StyleClasses = { "CmuLobbyBody" },
    };
    private readonly OptionButton _filter = new() { Name = "DeploymentFilter" };
    private readonly Button _reset = new() { Text = Loc.GetString("cmu-join-clear") };
    private readonly Label _total = new() { StyleClasses = { "CmuLobbyCode" } };
    private readonly Label _message = new() { StyleClasses = { "CmuLobbyBody" }, ClipText = true };
    private readonly BoxContainer _stations = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        VerticalExpand = true,
        SeparationOverride = 5,
    };
    private readonly BoxContainer _notice = new()
    {
        VerticalExpand = true,
        VerticalAlignment = VAlignment.Center,
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 7,
        Margin = new Thickness(8, 18),
    };
    private readonly Label _noticeTitle = new()
    {
        Align = Label.AlignMode.Center,
        StyleClasses = { "CmuLobbyStrong" },
        ClipText = true,
    };
    private readonly RichTextLabel _noticeText = new()
    {
        HorizontalAlignment = HAlignment.Center,
        StyleClasses = { "CmuLobbyBody" },
    };
    private readonly CmuDepartureTrace _trace = new();
    private readonly ScrollContainer _directory = new() { VerticalExpand = true, HScrollEnabled = false };
    private readonly BoxContainer _tools = new() { SeparationOverride = 5 };
    private HumanoidCharacterProfile? _viewedProfile;
    private bool _terminal;

    private YautjaHuntLobbySystem Hunt => _entitySystem.GetEntitySystem<YautjaHuntLobbySystem>();

    private void InitializeDeparture()
    {
        _directory.AddChild(_stations);
        _notice.AddChild(_noticeTitle);
        _notice.AddChild(_noticeText);
        _tools.AddChild(_query);
        _tools.AddChild(_filter);
        _tools.AddChild(_reset);
        foreach (var mode in Enum.GetValues<ShowJobs>())
            _filter.AddItem(Loc.GetString($"cmu-join-filter-{mode.ToString().ToLowerInvariant()}"), (int) mode);
        _filter.SelectId(0);
        _query.OnTextChanged += _ => FilterAssignments(true);
        _filter.OnItemSelected += e =>
        {
            _filter.SelectId(e.Id);
            FilterAssignments(true);
        };
        _reset.OnPressed += _ =>
        {
            _query.Text = "";
            _filter.SelectId(0);
            FilterAssignments(true);
        };
    }

    private void OnDepartureMode(bool _)
    {
        if (_terminal != CmuDeparture.Enabled(this, _configManager))
            RebuildUI();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_terminal && !ReferenceEquals(_viewedProfile, _preferencesManager.Preferences?.SelectedCharacter))
            RebuildUI();
    }

    private bool RosterChanged()
    {
        if (!_terminal)
            return false;

        return _stationLabels.Count != _gameTicker.StationNames.Count ||
               _gameTicker.StationNames.Any(p => _stationLabels.GetValueOrDefault(p.Key) != p.Value) ||
               _gameTicker.JobWeightsByStation.Count != _stationWeights.Count ||
               _gameTicker.JobWeightsByStation.Any(p => !_stationWeights.TryGetValue(p.Key, out var id) || id != p.Value);
    }

    private bool BuildDeparture()
    {
        _terminal = CmuDeparture.Enabled(this, _configManager);
        _total.Orphan();
        _notice.Orphan();
        _assignments.Clear();
        _stations.ReleaseChildren();
        _stationLabels.Clear();
        _stationWeights.Clear();
        Title = Loc.GetString("late-join-gui-title");
        if (!_terminal)
        {
            _closed.FontColorOverride = null;
            _closed.ClipText = false;
            _closed.ToolTip = null;
            return false;
        }

        _viewedProfile = _preferencesManager.Preferences?.SelectedCharacter as HumanoidCharacterProfile;
        Title = CmuDeparture.Title(_factionFilter);
        _closed.FontColorOverride = Ink.Caution;
        _closed.ClipText = true;
        _closed.ToolTip = _closed.Text;
        var profile = Loc.GetString("cmu-join-profile", ("name", _viewedProfile?.Name ?? "—"));
        _base.AddChild(new BoxContainer
        {
            MinHeight = 30,
            Children =
            {
                new Label
                {
                    Text = profile, ToolTip = profile, ClipText = true, MouseFilter = MouseFilterMode.Stop,
                    HorizontalExpand = true, StyleClasses = { "CmuLobbyStrong" },
                },
                _total,
            },
        });
        _base.AddChild(_trace);
        _base.AddChild(_tools);
        _base.AddChild(_message);
        _base.AddChild(_directory);

        var back = new Button
        {
            Name = "ChangeFaction",
            Text = Loc.GetString("cmu-join-back"),
            Visible = FactionsRequested != null,
            MinHeight = 32,
            HorizontalExpand = true,
        };
        back.OnPressed += _ =>
        {
            if (!IsOpen || !_gameTicker.IsGameStarted)
                return;
            Close();
            FactionsRequested?.Invoke();
        };
        _base.AddChild(new BoxContainer { SeparationOverride = 6, Children = { back, CmuDeparture.Observe(_gameTicker) } });
        foreach (var (id, jobs) in _gameTicker.JobsAvailable)
            _listedJobs[id] = jobs.Keys.ToHashSet();
        foreach (var (id, weights) in _gameTicker.JobWeightsByStation)
            _stationWeights[id] = weights;
        foreach (var (id, station) in _gameTicker.StationNames)
        {
            _stationLabels[id] = station;
            AddStation(id, station);
        }
        _stations.AddChild(_notice);
        RefreshAvailability();
        CrtLobbyTheme.Apply(_base);
        return true;
    }

    private void AddStation(NetEntity id, string station)
    {
        var rows = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2,
            Visible = !_folded.Contains(id),
        };
        var heading = new Button
        {
            Name = "Station",
            Text = station,
            ToolTip = station,
            ClipText = true,
            HorizontalExpand = true,
            ToggleMode = true,
            Pressed = rows.Visible,
            TextAlign = Label.AlignMode.Left,
        };
        heading.OnToggled += args =>
        {
            rows.Visible = args.Pressed;
            if (args.Pressed)
                _folded.Remove(id);
            else
                _folded.Add(id);
        };
        var bar = new BoxContainer { SeparationOverride = 4, Children = { heading } };
        if (_configManager.GetCVar(CCVars.CrewManifestWithoutEntity))
        {
            var manifest = new Button { Text = Loc.GetString("crew-manifest-button-label") };
            manifest.OnPressed += _ =>
            {
                if (manifest.VisibleInTree && _gameTicker.StationNames.ContainsKey(id))
                    _crewManifest.RequestCrewManifest(id);
            };
            bar.AddChild(manifest);
        }
        _stations.AddChild(bar);
        _stations.AddChild(rows);
        _jobButtons[id] = new();
        foreach (var (department, jobs) in CmuDeparture.Departments(_gameTicker, _prototypeManager, Hunt, id, _factionFilter))
        {
            var name = Loc.GetString(department.Name);
            var group = new BoxContainer
            {
                Name = department.ID,
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                SeparationOverride = 2,
            };
            var label = new Label
            {
                Text = name.ToUpperInvariant(),
                ClipText = true,
                Margin = new Thickness(9, 3),
                StyleClasses = { "CmuLobbyStrong" },
            };
            group.AddChild(new PanelContainer
            {
                PanelOverride = new StyleBoxFlat
                {
                    BackgroundColor = Ink.Surface2, BorderColor = Ink.TextDim, BorderThickness = new Thickness(3, 0, 0, 0),
                },
                Children = { label },
            });
            rows.AddChild(group);
            foreach (var job in jobs)
                AddAssignment(id, station, group, name, job);
        }
    }

    private void AddAssignment(NetEntity station, string stationName, BoxContainer group, string section, JobPrototype job)
    {
        var name = new Label
        {
            ClipText = true,
            HorizontalExpand = true,
            VerticalAlignment = VAlignment.Center,
            StyleClasses = { "CmuLobbyBody" },
        };
        var capacity = new Label { VerticalAlignment = VAlignment.Center, StyleClasses = { "CmuLobbyStrong" } };
        var button = new JobButton(name, job.ID, job.LocalizedName, _gameTicker.JobsAvailable[station][job.ID])
        {
            MinHeight = 38,
            HorizontalExpand = true,
        };
        var icon = new TextureRect
        {
            Texture = _sprites.Frame0(_prototypeManager.Index(job.Icon).Icon),
            SetSize = new Vector2(22),
            VerticalAlignment = VAlignment.Center,
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
        };
        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 2,
            Children = { new BoxContainer { SeparationOverride = 7, Children = { icon, name, capacity } } },
        };
        button.AddChild(body);
        var detail = $"{job.LocalizedName}\n{job.LocalizedDescription}";
        if (!_jobRequirements.IsAllowed(job, _viewedProfile, out var reason))
        {
            button.RequirementsDenied = true;
            if (!reason.IsEmpty)
            {
                var why = new RichTextLabel { Margin = new Thickness(29, 0, 2, 5), StyleClasses = { "CmuLobbyProse" } };
                why.SetMessage(reason, Ink.Caution);
                body.AddChild(why);
                detail += $"\n{reason}";
            }
        }
        button.ToolTip = detail;
        button.OnPressed += args =>
        {
            // A profile swap or server capacity change can race a mouse release.
            if (!button.VisibleInTree || button.Disabled ||
                !_gameTicker.JobsAvailable.TryGetValue(station, out var current) ||
                !current.TryGetValue(job.ID, out var left) || left == 0 && !CmuJobOpenAtZero(job.ID) ||
                !_jobRequirements.IsAllowed(job, _preferencesManager.Preferences?.SelectedCharacter as HumanoidCharacterProfile, out _))
                return;
            SelectedId.Invoke((station, job.ID));
        };
        if (!_jobButtons[station].TryGetValue(job.ID, out var buttons))
            _jobButtons[station][job.ID] = buttons = new List<JobButton>();
        buttons.Add(button);
        _assignments.Add(new Assignment(station, group, button, capacity, $"{job.LocalizedName} {section} {stationName} {job.ID}"));
        group.AddChild(button);
    }

    private void FilterAssignments(bool search = false)
    {
        if (!_terminal)
            return;
        var words = _query.Text.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var mode = (ShowJobs) _filter.SelectedId;
        var categories = new HashSet<BoxContainer>();
        var total = new HashSet<(NetEntity, string)>();
        var open = 0;
        foreach (var row in _assignments)
        {
            var button = row.Button;
            var locked = button.RequirementsDenied;
            var full = !locked && button.Amount == 0 && !CmuJobOpenAtZero(button.JobId);
            button.JobLabel.Text = button.JobLocalisedName;
            row.Capacity.FontColorOverride = button.Disabled ? Ink.Caution : Ink.TextBright;
            row.Capacity.Text = _closed.Visible ? Loc.GetString("cmu-join-closed")
                : locked ? Loc.GetString("cmu-join-locked")
                : full ? Loc.GetString("cmu-join-full")
                : button.Amount == null ? Loc.GetString("cmu-join-unlimited")
                : button.Amount == 0 ? Loc.GetString("cmu-join-exempt")
                : Loc.GetString("cmu-join-spots", ("count", button.Amount.Value));
            var match = mode switch
            {
                ShowJobs.Open => !button.Disabled,
                ShowJobs.Full => full,
                ShowJobs.Locked => locked,
                _ => true,
            };
            button.Visible = match && words.All(word => row.Keywords.Contains(word, StringComparison.CurrentCultureIgnoreCase));
            if (!button.Visible)
                continue;
            categories.Add(row.Category);
            if (total.Add((row.Station, button.JobId)) && !button.Disabled)
                open++;
        }
        foreach (var row in _assignments)
            row.Category.Visible = categories.Contains(row.Category);
        _reset.Disabled = mode == ShowJobs.All && _query.Text.Length == 0;
        _total.Text = Loc.GetString("cmu-join-count", ("open", open), ("total", total.Count));
        _notice.Visible = total.Count == 0;
        if (_notice.Visible)
        {
            var waiting = !_gameTicker.IsGameStarted;
            var filtered = _assignments.Count > 0 && !_closed.Visible;
            _noticeTitle.Text = Loc.GetString(waiting ? "cmu-join-waiting"
                : filtered ? "cmu-join-empty" : "cmu-join-none");
            _noticeTitle.FontColorOverride = Ink.TextBright;
            _noticeText.SetMessage(Loc.GetString(filtered ? "cmu-join-retry" : "cmu-join-automatic"), Ink.Text);
        }
        _message.Visible = !_closed.Visible && !_notice.Visible;
        _message.Text = Loc.GetString("cmu-join-direct");
        _message.ToolTip = _message.Text;
        _message.MouseFilter = MouseFilterMode.Stop;
        if (search)
            _directory.VScroll = _directory.VScrollTarget = 0;
    }
}
