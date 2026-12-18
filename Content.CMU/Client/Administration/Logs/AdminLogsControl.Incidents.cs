using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client.Administration.UI.CustomControls;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Robust.Client.Graphics;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;
using Robust.Shared.Maths;

namespace Content.Client.Administration.UI.Logs;

public sealed partial class AdminLogsControl
{
    internal event Action? CMURequest;
    internal event Action<CMUFollowFightRequest>? CMUFollow;
    internal event Action<CMUReplayRequest>? CMURequestReplay;
    internal event Action<CMUSceneRequest>? CMURequestScene;
    internal event Action<List<Guid>>? CMUPlayerChanged;
    internal DateTime? CMURoundStart;
    internal DateTime? CMUBefore;
    internal DateTime? CMUAfter;
    internal DateOrder CMUOrder;
    internal bool CMUAllPlayers = true;

    private readonly Dictionary<Guid, string> _names = new();
    private readonly List<Guid> _tabs = new();
    private readonly List<Button> _groups = new();
    private readonly LineEdit _clock = new() { SetWidth = 122 };
    private readonly Label _range = new() { VerticalAlignment = VAlignment.Center, FontColorOverride = Color.FromHex("#A2BCD3") };
    private readonly List<SharedAdminLog> _sequence = new();
    private readonly CMUIncidentMap _map = new();
    private float _reviewShare = 0.4f;
    private bool _expandedReview;
    private readonly Button _expandReview = new();
    private readonly BoxContainer _reviewContent = new() { HorizontalExpand = true, SeparationOverride = 8 };
    private readonly ChatSplitResizeHandle _reviewDivider = new()
    {
        SetWidth = 6, Horizontal = true, VerticalExpand = true,
        PanelOverride = new StyleBoxFlat { BackgroundColor = Color.FromHex("#42647A") },
    };
    private readonly RichTextLabel _eventTitle = new() { HorizontalExpand = true };
    private readonly RichTextLabel _location = new() { HorizontalExpand = true };
    private readonly RichTextLabel _nearby = new() { HorizontalExpand = true };
    private readonly ScrollContainer _details = new() { VerticalExpand = true, HScrollEnabled = false };
    private readonly Button _rawToggle = new() { ToggleMode = true };
    private AdminLogLabel? _selected;
    private bool _revealSelected;
    private int? _showingRound;
    private readonly RichTextLabel _raw = new() { HorizontalExpand = true };
    private readonly WrapContainer _actors = new() { SeparationOverride = 4, CrossSeparationOverride = 3 };
    private readonly Button _play = new();
    private readonly OptionButton _span = new();
    private readonly int[] _seconds = [15, 30, 60, 300];
    private int _index;
    private float _elapsed;
    private bool _playing;
    private DateTime? _center;
    private int _knownRound;
    private bool _initialized;
    private Popup? _menu;
    private readonly Button _back = new();
    private ReviewFilter? _previous;
    private int? _inspectId;
    private sealed record ReviewFilter(string Search, HashSet<LogType> Types, HashSet<LogImpact> Levels,
        List<Guid> Players, bool Everyone, bool NonPlayers, int Span, DateTime? Time, int Event);

    private static Button ActionButton(string key, Action action)
    {
        var button = new Button { Text = Loc.GetString(key) };
        button.OnPressed += _ => action();
        return button;
    }

    private void CMUInitializeReview()
    {
        CMUAdvanced.OnToggled += _ => LayoutReview();
        foreach (var group in new[] { "priority", "combat", "medical", "items", "chat", "roles", "all" })
        {
            var id = _groups.Count;
            var button = ActionButton("cmu-logs-" + group, () => Preset(id));
            _groups.Add(button);
            CMUGroupBar.AddChild(button);
        }
        CMUFollowButton.OnPressed += _ => FollowLive();
        CMUFilterToggle.OnToggled += _ => LayoutReview();

        _clock.PlaceHolder = Loc.GetString("cmu-logs-time");
        _clock.ToolTip = Loc.GetString("cmu-logs-time-help");
        _clock.OnTextEntered += _ => Jump();
        CMUTimeBar.AddChild(_clock);
        for (var i = 0; i < _seconds.Length; i++)
            _span.AddItem($"±{_seconds[i]}s", i);
        _span.SelectId(1);
        _span.OnItemSelected += e =>
        {
            _span.SelectId(e.Id);
            if (_center is { } center)
                Around(center);
        };
        CMUTimeBar.AddChild(_span);
        _back.Text = Loc.GetString("cmu-logs-back");
        _back.Visible = false;
        _back.OnPressed += _ => RestoreFilter();
        CMUTimeBar.AddChild(_back);
        CMUTimeBar.AddChild(ActionButton("cmu-logs-jump", Jump));
        CMUTimeBar.AddChild(ActionButton("cmu-logs-earlier", () => Shift(-1)));
        CMUTimeBar.AddChild(ActionButton("cmu-logs-later", () => Shift(1)));
        CMUTimeBar.AddChild(ActionButton("cmu-logs-latest", Latest));
        CMUTimeBar.AddChild(_range);

        var controls = new WrapContainer { SeparationOverride = 4, CrossSeparationOverride = 4 };
        _replay.OnPressed += _ => RequestReplay();
        controls.AddChild(_replay);
        _expandReview.OnPressed += _ => ExpandReview(!_expandedReview);
        controls.AddChild(_expandReview);
        CMUFeed.Parent!.AddChild(_reviewDivider);
        _reviewDivider.SetPositionInParent(CMUFeed.GetPositionInParent() + 1);
        _reviewDivider.ToolTip = Loc.GetString("cmu-logs-drag-divider");
        _reviewDivider.OnDragged += args =>
        {
            var width = CMUFeed.Width + CMUInspector.Width;
            if (width > 0)
                ResizeReview((CMUInspector.GlobalPosition.X + CMUInspector.Width - args.GlobalPosition.X) / width);
        };
        controls.AddChild(ActionButton("cmu-logs-prev", () => Step(-1)));
        _play.Text = Loc.GetString("cmu-logs-play-list");
        _play.OnPressed += _ =>
        {
            if (!_playing && _index == _sequence.Count - 1)
                ShowEvent(0);
            SetPlaying(!_playing);
        };
        controls.AddChild(_play);
        controls.AddChild(ActionButton("cmu-logs-next", () => Step(1)));
        controls.AddChild(ActionButton("cmu-logs-close", CloseReview));
        CMUReview.AddChild(controls);
        CMUReview.AddChild(_eventTitle);
        var details = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true,
            SeparationOverride = 7,
        };
        details.AddChild(_raw);
        details.AddChild(_location);
        var sizing = new WrapContainer { SeparationOverride = 4 };
        sizing.AddChild(ActionButton("cmu-logs-smaller", () => ResizeReview(_reviewShare - 0.1f)));
        sizing.AddChild(ActionButton("cmu-logs-larger", () => ResizeReview(_reviewShare + 0.1f)));
        sizing.AddChild(ActionButton("cmu-logs-zoom-out", () => _map.Zoom(-1)));
        sizing.AddChild(ActionButton("cmu-logs-zoom-in", () => _map.Zoom(1)));
        sizing.AddChild(ActionButton("cmu-logs-fit", () => _map.SetZoom(0)));
        var utilities = new Button { Text = Loc.GetString("cmu-logs-utilities"), ToggleMode = true };
        utilities.OnToggled += args => _map.ShowSubfloor = args.Pressed;
        sizing.AddChild(utilities);
        var image = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            HorizontalExpand = true, SizeFlagsStretchRatio = 2, SeparationOverride = 5,
        };
        image.AddChild(sizing);
        image.AddChild(_map);
        _map.OnVisibilityChanged += _ => image.Visible = _map.Visible;
        _reviewContent.AddChild(image);
        _reviewContent.AddChild(details);
        details.AddChild(_nearby);
        _map.Describe += text => _nearby.SetMessage(text, Color.FromHex("#ABC5DB"));
        details.AddChild(_actors);
        _details.AddChild(_reviewContent);
        CMUReview.AddChild(_details);

        var actions = new WrapContainer { SeparationOverride = 4, CrossSeparationOverride = 4 };
        actions.AddChild(ActionButton("cmu-logs-around", () => Explore(_sequence[_index], false)));
        actions.AddChild(ActionButton("cmu-logs-after", () => Explore(_sequence[_index], true)));
        actions.AddChild(ActionButton("cmu-logs-context", () => CMUContext(_sequence[_index])));
        _rawToggle.Text = Loc.GetString("cmu-logs-raw");
        _rawToggle.OnToggled += _ => UpdateMessage();
        actions.AddChild(_rawToggle);
        CMUReview.AddChild(actions);
        Preset(0, false);
        Latest(false);
        RoundSpinBox.ValueChanged += _ =>
        {
            if (_knownRound == SelectedRoundId)
                return;
            _knownRound = SelectedRoundId;
            UpdateFollow();
            _previous = null;
            _back.Visible = false;
            _inspectId = null;
            if (_initialized)
                CMURoundStart = null;
            Latest(false);
            CloseReview();
            if (CurrentRound != 0 && _initialized)
                CMURequest?.Invoke();
            _initialized = true;
        };
    }

    // Select the visible panes before children are measured, including the first frame after resizing.
    private Vector2 _layoutSize;

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        if (float.IsFinite(availableSize.X) && float.IsFinite(availableSize.Y) && _layoutSize != availableSize)
            LayoutReview(availableSize);
        return base.MeasureOverride(availableSize);
    }

    private void LayoutReview() => LayoutReview(Size.X > 0 ? Size : _layoutSize);

    internal void ResizeReview(float share)
    {
        _reviewShare = Math.Clamp(share, 0.32f, 0.76f);
        LayoutReview();
    }

    internal void ExpandReview(bool expand)
    {
        _expandedReview = expand;
        LayoutReview();
        _details.SetScrollValue(Vector2.Zero);
    }

    private void LayoutReview(Vector2 size)
    {
        _layoutSize = size;
        var width = size.X > 0 ? size.X : 1200;
        _expandReview.Text = Loc.GetString(_expandedReview ? "cmu-logs-restore" : "cmu-logs-expand");
        CMUSidebar.Visible = !_expandedReview && CMUFilterToggle.Pressed;
        CMUTypePanel.Visible = CMUAdvanced.Pressed;
        CMUPlayerPanel.Visible = !CMUAdvanced.Pressed || size.Y >= 680;
        var available = width - (CMUSidebar.Visible ? 330 : 16);
        var filtersOnly = CMUSidebar.Visible && available < 390;
        CMUGroupBar.Visible = !filtersOnly;
        CMUTimeBar.Visible = !filtersOnly;
        CMUInspector.Visible = !filtersOnly && _sequence.Count > 0;
        CMUFeed.Visible = !filtersOnly && (!CMUInspector.Visible || available >= 890 && !_expandedReview);
        _reviewDivider.Visible = CMUInspector.Visible && CMUFeed.Visible;
        var fraction = _reviewDivider.Visible ? Math.Clamp(_reviewShare, 345 / available, 1 - 280 / available) : 1;
        CMUInspector.SizeFlagsStretchRatio = fraction;
        CMUFeed.SizeFlagsStretchRatio = Math.Max(0.01f, 1 - fraction);
        var wide = available * fraction >= 800;
        _reviewContent.Orientation = wide ? BoxContainer.LayoutOrientation.Horizontal : BoxContainer.LayoutOrientation.Vertical;
        var height = _expandedReview ? 0.74f : Math.Clamp(_reviewShare + 0.04f, 0.36f, 0.76f);
        _map.SetHeight = Math.Max(175, Math.Min(available * fraction * (wide ? 0.64f : 1) - 36, size.Y * height));
        if (!CMUInspector.Visible)
            SetPlaying(false);
        if (_selected != null)
            _revealSelected = true;
    }

    private void Preset(int id, bool request = true)
    {
        var types = id switch
        {
            1 => CMULogGroups.Combat,
            2 => CMULogGroups.Medical,
            3 => CMULogGroups.Items,
            4 => new[] { LogType.Chat, LogType.AdminMessage, LogType.CrayonDraw },
            5 => new[] { LogType.AntagSelection, LogType.GhostRoleTaken, LogType.RoundStartJoin, LogType.LateJoin,
                LogType.CMUThirdPartyCall, LogType.RMCSpawnJob, LogType.RMCXenoSpawn },
            _ => Enum.GetValues<LogType>(),
        };
        SetTypesSelection(types.ToHashSet());
        SetLevels(id == 0 ? [LogImpact.High, LogImpact.Extreme] : null);
        for (var i = 0; i < _groups.Count; i++)
            _groups[i].Disabled = i == id;
        if (request)
            CMURequest?.Invoke();
    }

    private void SetLevels(HashSet<LogImpact>? levels)
    {
        SelectedImpacts.Clear();
        foreach (var control in LogImpactContainer.Children)
        {
            if (control is not AdminLogImpactButton button)
                continue;
            button.Pressed = levels == null || levels.Contains(button.Impact);
            if (button.Pressed)
                SelectedImpacts.Add(button.Impact);
        }
        UpdateLogs();
    }

    internal void CMUShowAllLevels()
    {
        SetLevels(null);
        CMUCustomTypes();
    }

    private void CMUCustomTypes()
    {
        foreach (var button in _groups)
            button.Disabled = false;
    }

    internal static bool TryTime(string input, DateTime reference, DateTime? round, out DateTime result)
    {
        result = default;
        input = input.Trim();
        var relative = input.StartsWith('+');
        if (relative)
            input = input[1..];
        if (!TimeSpan.TryParseExact(input, [@"h\:mm\:ss", @"hh\:mm\:ss", @"h\:mm", @"hh\:mm"],
                CultureInfo.InvariantCulture, out var time))
            return false;
        if (relative)
        {
            if (round == null)
                return false;
            result = DateTime.SpecifyKind(round.Value, DateTimeKind.Utc).Add(time);
            return true;
        }
        var anchor = DateTime.SpecifyKind(round ?? reference, DateTimeKind.Utc).ToLocalTime();
        var local = anchor.Date.Add(time);
        if (round != null && local < anchor.AddHours(-1))
            local = local.AddDays(1);
        result = local.ToUniversalTime();
        return true;
    }

    // Temporarily widen the search to all actions by this event's participants.
    // Returning restores the original query, including manual filters.
    internal void Explore(SharedAdminLog log, bool after)
    {
        _previous ??= new ReviewFilter(Search, [.. SelectedTypes], [.. SelectedImpacts],
            [.. SelectedPlayers], CMUAllPlayers, IncludeNonPlayerLogs, _span.SelectedId, _center, log.Id);
        _back.Visible = true;
        LogSearch.SetText("");
        Preset(6, false);
        var players = log.Players.Distinct().ToList();
        SelectPlayers(players);
        CMUAllPlayers = players.Count == 0;
        IncludeNonPlayersButton.Pressed = IncludeNonPlayerLogs = CMUAllPlayers;
        if (CMUAllPlayers)
            SelectEveryone();
        foreach (var id in players)
        {
            if (!_tabs.Contains(id))
                _tabs.Add(id);
        }
        CMUPlayerChanged?.Invoke(players);
        RefreshTabs();
        _inspectId = log.Id;
        Around(after ? log.Date.AddSeconds(_seconds[_span.SelectedId]) : log.Date);
    }

    private void SelectEveryone()
    {
        SelectPlayers(_names.Keys.ToList());
        CMUAllPlayers = true;
    }

    internal void RestoreFilter()
    {
        if (_previous is not { } saved)
            return;
        _previous = null;
        _back.Visible = false;
        LogSearch.SetText(saved.Search);
        SetTypesSelection(saved.Types);
        SetLevels(saved.Levels);
        CMUCustomTypes();
        _span.SelectId(saved.Span);
        IncludeNonPlayersButton.Pressed = IncludeNonPlayerLogs = saved.NonPlayers;
        if (saved.Everyone)
            SelectEveryone();
        else
            SelectPlayers(saved.Players);
        CMUPlayerChanged?.Invoke(saved.Everyone ? [] : saved.Players);
        RefreshTabs();
        _inspectId = saved.Event;
        if (saved.Time is { } time)
            Around(time);
        else
            Latest();
    }

    private void CMUReviewPage(List<SharedAdminLog> logs)
    {
        if (_clip != null)
            return;
        if (_inspectId == null && !CMUInspector.Visible)
            return;
        var selected = _inspectId ?? _sequence[_index].Id;
        if (!logs.Any(log => log.Id == selected) && !CMUInspector.Visible)
            return;
        _inspectId = null;
        var current = CMUInspector.Visible ? _sequence[_index] : logs.First(log => log.Id == selected);
        CMUInspect(current);
    }

    private void Jump()
    {
        if (TryTime(_clock.Text, DateTime.UtcNow, CMURoundStart, out var time))
            Around(time);
        else
            _range.Text = Loc.GetString("cmu-logs-invalid-time");
    }

    private void Shift(int direction)
    {
        var seconds = _seconds[_span.SelectedId];
        var anchor = _center ?? DateTime.UtcNow.AddSeconds(-seconds);
        Around(anchor.AddSeconds(direction * seconds * 2));
    }

    private void Around(DateTime center)
    {
        _center = DateTime.SpecifyKind(center, DateTimeKind.Utc);
        var seconds = _seconds[_span.SelectedId];
        CMUAfter = _center.Value.AddSeconds(-seconds).AddTicks(-1);
        CMUBefore = _center.Value.AddSeconds(seconds);
        CMUOrder = DateOrder.Ascending;
        _clock.Text = _center.Value.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        _range.Text = $"{CMUAfter.Value.AddTicks(1).ToLocalTime():HH:mm:ss} – {CMUBefore.Value.ToLocalTime():HH:mm:ss}";
        _range.ToolTip = _range.Text;
        CMURequest?.Invoke();
    }

    private void Latest() => Latest(true);

    private void Latest(bool request)
    {
        _center = CMUAfter = CMUBefore = null;
        CMUOrder = DateOrder.Descending;
        _clock.Text = "";
        _range.Text = Loc.GetString("cmu-logs-newest");
        _range.ToolTip = _range.Text;
        if (request)
            CMURequest?.Invoke();
    }

    internal void CMUUpdateNames(Dictionary<Guid, string> players)
    {
        _names.Clear();
        foreach (var pair in players)
            _names[pair.Key] = pair.Value;
        if (CMUAllPlayers)
        {
            SelectedPlayers.Clear();
            SelectedPlayers.UnionWith(players.Keys);
        }
        RefreshTabs();
    }

    internal void CMUSeedTabs(List<Guid> players)
    {
        foreach (var id in players)
        {
            if (!_tabs.Contains(id))
                _tabs.Add(id);
        }
        CMUShowAllLevels();
        RefreshTabs();
    }

    // Keep Button.Text intact for sorting, search and selection. Use a wrapping label for display.
    private static void CMUWrapButton(Button button, string caption)
    {
        button.Label.Visible = false;
        button.ToolTip = button.Text;
        var label = new RichTextLabel { MouseFilter = MouseFilterMode.Ignore };
        label.SetMessage(caption);
        button.AddChild(label);
    }

    internal Button CMUPlayerButton(Guid id)
    {
        var name = _names.GetValueOrDefault(id, Loc.GetString("cmu-logs-player"));
        var button = new Button { Text = name };
        CMUWrapButton(button, name);
        button.OnPressed += _ => OpenTab(id);
        return button;
    }

    private void OpenTab(Guid? player)
    {
        if (player is { } id && !_tabs.Contains(id))
            _tabs.Add(id);
        if (player != null && _groups[0].Disabled)
            Preset(6, false);
        if (player is { } selected)
            SelectPlayers(new List<Guid> { selected });
        else
            SelectEveryone();
        CMUPlayerChanged?.Invoke(CMUAllPlayers ? [] : SelectedPlayers.ToList());
        RefreshTabs();
        CMURequest?.Invoke();
    }

    private void RefreshTabs()
    {
        CMUTabScroll.Visible = _tabs.Count != 0;
        CMUTabs.RemoveAllChildren();
        var all = ActionButton("cmu-logs-everyone", () => OpenTab(null));
        all.Disabled = CMUAllPlayers;
        CMUTabs.AddChild(all);
        foreach (var id in _tabs)
        {
            var tab = CMUPlayerButton(id);
            tab.Disabled = !CMUAllPlayers && SelectedPlayers.Count == 1 && SelectedPlayers.Contains(id);
            CMUTabs.AddChild(tab);
            CMUTabs.AddChild(ActionButton("cmu-logs-remove", () =>
            {
                _tabs.Remove(id);
                if (SelectedPlayers.Contains(id) && !CMUAllPlayers)
                    OpenTab(null);
                else
                    RefreshTabs();
            }));
        }
    }

    internal void CMUContext(SharedAdminLog log)
    {
        _menu?.Close();
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        var popup = _menu = new Popup { Children = { new PanelContainer { Children = { list } } } };
        void Add(string title, Action action)
        {
            var button = new Button { Text = title };
            button.OnPressed += _ =>
            {
                popup.Close();
                action();
            };
            list.AddChild(button);
        }

        Add(Loc.GetString("cmu-logs-inspect"), () => CMUInspect(log));
        Add(Loc.GetString("cmu-logs-around"), () => Explore(log, false));
        Add(Loc.GetString("cmu-logs-after"), () => Explore(log, true));
        foreach (var id in log.Players.Distinct())
            Add(_names.GetValueOrDefault(id, Loc.GetString("cmu-logs-player")), () => OpenTab(id));

        if (SelectedRoundId == CurrentRound && log.Points != null)
        {
            foreach (var point in log.Points)
            {
                var label = Loc.GetString("cmu-logs-jump-tile", ("name", point.Name),
                    ("x", point.X), ("y", point.Y), ("map", point.Map));
                // The existing server command checks teleport permission. No message text becomes a command.
                Add(label, () => IoCManager.Resolve<IClientConsoleHost>().ExecuteCommand(
                    string.Format(CultureInfo.InvariantCulture, "tp {0} {1} {2}", point.X + 0.5, point.Y + 0.5, point.Map)));
            }
        }

        UserInterfaceManager.ModalRoot.AddChild(popup);
        popup.OnPopupHide += () => popup.Orphan();
        popup.OpenAtMouse();
    }

    private void SetPlaying(bool play)
    {
        _playing = play;
        _elapsed = 0;
        _play.Text = Loc.GetString(play ? "cmu-logs-pause" : "cmu-logs-play-list");
    }

    private void Step(int step)
    {
        SetPlaying(false);
        ShowEvent(Math.Clamp(_index + step, 0, _sequence.Count - 1));
    }

    private void CloseReview()
    {
        _expandedReview = false;
        SetPlaying(false);
        _selected?.CMUHighlight(false);
        _selected = null;
        _showingRound = null;
        _map.ClearSprites();
        _sequence.Clear();
        LayoutReview();
        CloseClip();
        UpdateFollow();
    }

    internal void CMUReplacingLogs()
    {
        _menu?.Close();
        CloseReview();
        CMUListScroll.SetScrollValue(Vector2.Zero);
    }

    internal void CMUInspect(SharedAdminLog log)
    {
        SetPlaying(false);
        _sequence.Clear();
        foreach (var child in LogsContainer.Children)
        {
            if (child is AdminLogLabel { Visible: true } label)
                _sequence.Add(label.Log);
        }
        if (_sequence.Count == 0)
            return;
        _sequence.Sort((a, b) => a.Date == b.Date ? a.Id.CompareTo(b.Id) : a.Date.CompareTo(b.Date));
        if (Size.X is > 0 and < 1220)
            CMUFilterToggle.Pressed = false;
        LayoutReview();
        ShowEvent(Math.Max(0, _sequence.FindIndex(entry => entry.Id == log.Id)));
    }

    private void ShowEvent(int index)
    {
        CloseClip();
        _index = index;
        var log = _sequence[index];
        UpdateFollow();
        _replay.Visible = log.Points is { Length: > 0 };
        _replay.Disabled = true;
        _play.Disabled = _sequence.Count < 2;
        _showingRound = SelectedRoundId;
        _selected?.CMUHighlight(false);
        _selected = LogsContainer.Children.OfType<AdminLogLabel>().FirstOrDefault(row => row.Log.Id == log.Id);
        _selected?.CMUHighlight(true);
        _revealSelected = true;
        _details.SetScrollValue(Vector2.Zero);
        _eventTitle.SetMessage($"{index + 1}/{_sequence.Count}   {log.Date.ToLocalTime():HH:mm:ss.fff}   {AdminLogLabel.DisplayType(log)} · {log.Impact}",
            Color.FromHex("#8EDBF5"));
        UpdateMessage();
        _actors.RemoveAllChildren();
        foreach (var id in log.Players.Distinct())
            _actors.AddChild(CMUPlayerButton(id));
        _actors.Visible = _actors.ChildCount != 0;
        _map.SetEvent(log);
        if (log.Points is { Length: > 0 } points)
        {
            _location.SetMessage(DescribeLocation(points[0], null));
            _nearby.SetMessage(Loc.GetString("cmu-logs-loading"));
            CMURequestScene?.Invoke(new CMUSceneRequest(SelectedRoundId, log.Id));
        }
        else
        {
            _location.SetMessage(Loc.GetString("cmu-logs-unknown"));
            _nearby.SetMessage("");
        }
    }

    private static string DescribeLocation(CMULogPoint p, string? area)
    {
        var map = Loc.GetString("cmu-logs-map", ("map", p.Map), ("x", p.X), ("y", p.Y));
        return string.IsNullOrWhiteSpace(area) ? map : $"{area}   ·   {map}";
    }

    internal void CMUReceiveScene(CMUSceneReply reply)
    {
        if (_showingRound != reply.Round || _sequence.Count == 0 || _sequence[_index].Id != reply.Id ||
            _sequence[_index].Points is not { Length: > 0 } points)
            return;
        _location.SetMessage(DescribeLocation(points[0], reply.Scene?.Area));
        _map.SetScene(reply.Scene);
        _replay.Disabled = _pendingReplay != null;
    }

    private void UpdateMessage()
    {
        if (_sequence.Count == 0)
            return;
        var log = _sequence[_index];
        if (_rawToggle.Pressed)
            _raw.SetMessage(AdminLogMessageFormatter.Format(log.Type, log.Message));
        else
            _raw.SetMessage(AdminLogLabel.CMUSummary(log.Message));
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_revealSelected && CMUFeed.Visible && _selected is { } row && row.Height > 0)
        {
            _revealSelected = false;
            var y = row.Position.Y;
            var height = CMUListScroll.Height;
            var scroll = CMUListScroll.VScroll;
            if (y < scroll || y + row.Height > scroll + height)
                CMUListScroll.SetScrollValue(new Vector2(0, Math.Max(0, y - height * 0.25f)));
        }
        if (!_playing)
            return;
        var delay = _index + 1 >= _sequence.Count ? 0 :
            Math.Clamp((_sequence[_index + 1].Date - _sequence[_index].Date).TotalSeconds, 0.7, 2.5);
        if ((_elapsed += args.DeltaSeconds) < delay)
            return;
        if (_index + 1 >= _sequence.Count)
            SetPlaying(false);
        else
        {
            _elapsed = 0;
            ShowEvent(_index + 1);
        }
    }
}
