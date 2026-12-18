using System.Linq;
using Content.Shared.Preferences;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Ink = Content.Client.CMU14.Interface.CrtTerminalPalette;

namespace Content.Client.Lobby.UI.Roles;

/// <summary>
/// Persistent controls per roster. Only the rows are replaced when the profile or permissions
/// change. Search never changes eligibility, the underlying job priorities or other tabs.
/// </summary>
internal sealed class CmuJobDirectory : BoxContainer
{
    private enum Filter { All, Available, Selected, Locked, Gear, Rank }

    private sealed record Row(BoxContainer Section, BoxContainer Container, RequirementsSelector Selector,
        string Text, bool Gear, bool Rank);

    private float _fittedWidth = -1;
    private readonly List<Row> _rows = new();
    private readonly BoxContainer _jobs;
    private readonly ScrollContainer _scroll;
    private readonly LineEdit _search = new()
    {
        Name = "JobSearch",
        HorizontalExpand = true,
        PlaceHolder = Loc.GetString("cmu-jobs-search"),
        ToolTip = Loc.GetString("cmu-jobs-search-tip"),
        StyleClasses = { "CmuLobbyBody" },
    };
    private readonly OptionButton _filter = new() { Name = "JobFilter" };
    private readonly Label _count = new() { StyleClasses = { "CmuLobbyCode" } };
    private readonly Button _reset = new() { Text = Loc.GetString("cmu-jobs-reset") };
    private readonly Label _heading = new()
    {
        Text = Loc.GetString("cmu-jobs-heading"),
        Margin = new Thickness(7, 0),
        ClipText = true,
        HorizontalExpand = true,
        StyleClasses = { "CmuLobbyStrong" },
    };
    private readonly BoxContainer _columns = new() { SeparationOverride = 0, MinHeight = 26 };
    private readonly BoxContainer _header = new() { SeparationOverride = 0 };
    private readonly Label _empty = new()
    {
        Text = Loc.GetString("cmu-jobs-empty"),
        HorizontalAlignment = HAlignment.Center,
        Margin = new Thickness(0, 6),
        StyleClasses = { "CmuLobbyBody" },
    };

    public CmuJobDirectory(BoxContainer jobs, ScrollContainer scroll, (string, int)[] priorities)
    {
        _jobs = jobs;
        _scroll = scroll;
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 3;
        foreach (var filter in Enum.GetValues<Filter>())
            _filter.AddItem(Loc.GetString($"cmu-jobs-filter-{filter.ToString().ToLowerInvariant()}"), (int) filter);
        _filter.SelectId((int) Filter.All);
        _filter.OnItemSelected += args =>
        {
            _filter.SelectId(args.Id);
            Apply(true);
        };
        _search.OnTextChanged += _ => Apply(true);
        _reset.OnPressed += _ =>
        {
            _search.Text = string.Empty;
            _filter.SelectId((int) Filter.All);
            Apply(true);
        };

        var tools = new BoxContainer
        {
            SeparationOverride = 5,
            MinHeight = 30,
            Children = { _search, _filter, _count, _reset },
        };
        _reset.Label.AddStyleClass("CmuLobbyBody");
        _reset.AddStyleClass("CmuFileSelect");
        AddChild(tools);
        foreach (var (key, value) in priorities)
        {
            _columns.AddChild(new Label
            {
                Text = Loc.GetString(key),
                MouseFilter = MouseFilterMode.Stop,
                ToolTip = value == (int) JobPriority.High ? Loc.GetString("cmu-jobs-high-tip") : Loc.GetString(key),
                Align = Label.AlignMode.Center,
                HorizontalExpand = true,
                ClipText = true,
                StyleClasses = { "CmuLobbyStrong" },
            });
        }
        _header.AddChild(_heading);
        _header.AddChild(_columns);
        AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat { BackgroundColor = Ink.Surface2 },
            Children = { _header },
        });
        AddChild(_empty);
        _jobs.OnResized += Fit;
        _scroll.OnResized += Fit;
        CrtLobbyTheme.Apply(this);
    }

    public void ClearRows()
    {
        _rows.Clear();
        _fittedWidth = -1;
    }

    public void AddRow(BoxContainer section, BoxContainer container, RequirementsSelector selector,
        string searchable, bool gear, bool rank)
    {
        // Never re-enable an author-hidden department while filtering.
        if (section.Visible)
            _rows.Add(new Row(section, container, selector, searchable, gear, rank));
    }

    public void Apply(bool resetScroll = false)
    {
        var words = _search.Text.Split(' ', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var filter = (Filter) _filter.SelectedId;
        var count = 0;
        var available = 0;
        var sections = new HashSet<BoxContainer>();
        foreach (var row in _rows)
        {
            var matches = filter switch
            {
                Filter.Available => !row.Selector.JobLocked,
                Filter.Selected => row.Selector.Selected != (int) JobPriority.Never,
                Filter.Locked => row.Selector.JobLocked,
                Filter.Gear => row.Gear,
                Filter.Rank => row.Rank,
                _ => true,
            };
            row.Container.Visible = matches && words.All(word =>
                row.Text.Contains(word, StringComparison.CurrentCultureIgnoreCase));
            if (!row.Container.Visible)
                continue;
            if (!row.Selector.JobLocked)
                available++;
            sections.Add(row.Section);
            count++;
        }

        foreach (var row in _rows)
            row.Section.Visible = sections.Contains(row.Section);
        _count.Text = $"{count} / {_rows.Count}";
        _count.ToolTip = Loc.GetString("cmu-detail-eligibility",
            ("open", available), ("closed", count - available));
        _empty.Visible = count == 0;
        _reset.Disabled = _search.Text.Length == 0 && filter == Filter.All;
        if (resetScroll)
            _scroll.VScroll = _scroll.VScrollTarget = 0;
        Fit();
    }

    private void Fit()
    {
        var width = _jobs.Width;
        if (width <= 0)
            return;
        // The list shrinks by the live scroll bar width when it actually scrolls.
        var margin = MathF.Max(0, _scroll.Width - width);
        if (_header.Margin.Right != margin)
            _header.Margin = new Thickness(0, 0, margin, 0);
        if (_fittedWidth == width)
            return;
        _fittedWidth = width;
        var stacked = width < 590;
        var choices = stacked ? width : Math.Clamp(MathF.Round(width * 0.45f), 288, 478);
        _heading.Visible = !stacked;
        _count.Visible = width >= 430;
        _columns.SetWidth = choices;
        foreach (var row in _rows)
            row.Selector.FitJob(width, choices, stacked);
    }
}
