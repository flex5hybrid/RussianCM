using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Shared.Administration.Logs;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client.Administration.UI.Logs;

internal sealed partial class CMUReplayPanel
{
    // Keep deliveries across overlapping pages, including when playback reverses.
    // Render one batch of rows at a time so busy radio nets don't grow the control tree.
    internal sealed class Transcript
    {
        private readonly HashSet<long> _seen = new();
        public readonly List<CMUHeardLine> Lines = new();
        public int? Browsing;

        public void Merge(CMUListening data)
        {
            var count = Lines.Count;
            foreach (var line in data.Lines)
                if (_seen.Add(line.Id))
                    Lines.Add(line);
            if (count != Lines.Count)
                Lines.Sort((a, b) => a.At != b.At ? a.At.CompareTo(b.At) : a.Id.CompareTo(b.Id));
        }
    }

    private Transcript _history = new();
    private readonly BoxContainer _side = new()
        { Orientation = LayoutOrientation.Vertical, VerticalExpand = true, HorizontalExpand = true };
    private readonly ChatSplitResizeHandle _divider = new() { ToolTip = Loc.GetString("cmu-logs-drag-divider") };
    private readonly Button _expand = new();
    private readonly Button _eventsTab = new() { Text = Loc.GetString("cmu-logs-event-list"), HorizontalExpand = true };
    private readonly Button _heardTab = new() { Text = Loc.GetString("cmu-logs-heard"), HorizontalExpand = true };
    private readonly RichTextLabel _radio = new() { HorizontalExpand = true };
    private readonly ScrollContainer _heard = new() { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false };
    private readonly BoxContainer _lines = new() { Orientation = LayoutOrientation.Vertical, HorizontalExpand = true };
    private bool _hearing;
    private float _share = 0.64f;
    private int _radioIndex = -2;
    private int _visibleEnd = -1;
    private int _displayed = -1;
    private bool _scrollHeard;
    private const int Batch = 60;

    private void AddSidebar(bool visible)
    {
        if (_clip.Listening is { } data && data.Track == _follow)
            _history.Merge(data);
        var tabs = new BoxContainer { SeparationOverride = 4 };
        _eventsTab.OnPressed += _ => ShowHearing(false);
        _heardTab.OnPressed += _ => ShowHearing(true);
        tabs.AddChild(_eventsTab);
        tabs.AddChild(_heardTab);
        _side.AddChild(tabs);
        _side.AddChild(_feed);
        _side.AddChild(_radio);
        _heard.AddChild(_lines);
        _side.AddChild(_heard);
        _divider.OnDragged += args =>
        {
            var delta = args.GlobalPosition - _body.GlobalPosition;
            var horizontal = _body.Orientation == LayoutOrientation.Horizontal;
            var total = horizontal ? _body.Width : _body.Height;
            if (total > 0)
                ResizeSplit((horizontal ? delta.X : delta.Y) / total);
        };
        _body.AddChild(_divider);
        _body.AddChild(_side);
        ResizeSplit(_share);
        Expand(!visible);
        ShowHearing(_hearing);
    }

    internal void ShowHearing(bool show)
    {
        _hearing = show;
        _eventsTab.Disabled = !show;
        _heardTab.Disabled = show;
        _feed.Visible = !show;
        _radio.Visible = _heard.Visible = show;
        _scroll = true;
        UpdateListening();
    }

    internal void ResizeSplit(float share)
    {
        _share = Math.Clamp(share, 0.28f, 0.82f);
        _screen.SizeFlagsStretchRatio = _share;
        _side.SizeFlagsStretchRatio = 1 - _share;
    }

    internal void Expand(bool expanded)
    {
        _side.Visible = _divider.Visible = !expanded;
        _expand.Text = Loc.GetString(expanded ? "cmu-logs-restore" : "cmu-logs-expand");
        _screen.SyncBubbles();
    }

    private void LayoutDivider()
    {
        var horizontal = _body.Orientation == LayoutOrientation.Horizontal;
        _divider.Horizontal = horizontal;
        _divider.HorizontalExpand = !horizontal;
        _divider.VerticalExpand = horizontal;
        _divider.SetWidth = horizontal ? 6 : float.NaN;
        _divider.SetHeight = horizontal ? float.NaN : 6;
    }

    private static string ChatTitle(CMUChatKind kind, string? channel)
    {
        var label = Loc.GetString(kind switch
        {
            CMUChatKind.Say => "cmu-logs-say",
            CMUChatKind.Whisper => "cmu-logs-whisper",
            CMUChatKind.Radio => "cmu-logs-radio",
            CMUChatKind.RadioEmote => "cmu-logs-radio-action",
            CMUChatKind.SubtleEmote => "cmu-logs-subtle-action",
            _ => "cmu-logs-emote",
        });
        return string.IsNullOrWhiteSpace(channel) ? label : $"{label} · {channel}";
    }

    private static Color? ChatTint(CMUChatKind kind, string? accent) => kind switch
    {
        CMUChatKind.None => null,
        CMUChatKind.Radio => accent == null ? Color.LightGreen : Color.FromHex(accent),
        CMUChatKind.Whisper => Color.LightGray,
        CMUChatKind.Say => Color.LightBlue,
        _ => Color.FromHex("#E3B2FC"),
    };

    internal static string RadioDescription(CMURadioState state)
    {
        if (state.Off)
            return Loc.GetString("cmu-logs-off", ("device", state.Name));
        var text = state.Name;
        if (!string.IsNullOrEmpty(state.Muted))
        {
            if (!string.IsNullOrEmpty(state.Enabled))
                text += "\n" + Loc.GetString("cmu-logs-tuned", ("channels", state.Enabled));
            text += "\n" + Loc.GetString("cmu-logs-muted", ("channels", state.Muted));
        }
        return text;
    }

    private void UpdateListening()
    {
        if (!_hearing || !_side.Visible)
            return;
        var data = _clip.Listening;
        var radioIndex = data == null ? -1 : Array.FindLastIndex(data.Radios, r => r.At <= AbsoluteMillis);
        if (_radioIndex != radioIndex)
        {
            _radioIndex = radioIndex;
            var summary = Loc.GetString(_follow == 0 ? "cmu-logs-choose-listener" : "cmu-logs-no-recording");
            if (radioIndex >= 0)
            {
                var sample = data!.Radios[radioIndex];
                summary = string.Join("\n", new[] { sample.Radio, sample.Pack }.OfType<CMURadioState>().Select(RadioDescription));
                if (summary.Length == 0)
                    summary = Loc.GetString("cmu-logs-no-radio");
            }
            _radio.SetMessage(summary, Color.LightBlue);
        }
        if (_follow == 0)
            return;

        var lines = _history.Lines;
        var end = _history.Browsing ?? (lines.FindLastIndex(line => line.At <= AbsoluteMillis) + 1);
        if (_visibleEnd == end)
            return;
        var first = Math.Max(0, (Math.Max(1, end) - 1) / Batch * Batch);
        if (_visibleEnd < 0 || _visibleEnd > end || _displayed != first || _visibleEnd == 0)
        {
            _lines.RemoveAllChildren();
            _displayed = first;
            if (first > 0)
                _lines.AddChild(MakeButton("cmu-logs-earlier", () => Browse(first)));
            if (_history.Browsing != null)
            {
                if (end + Batch < lines.Count)
                    _lines.AddChild(MakeButton("cmu-logs-later", () => Browse(end + Batch)));
                _lines.AddChild(MakeButton("cmu-logs-cursor", () => Browse(null)));
            }
            if (end == 0)
                _lines.AddChild(new Label { Text = Loc.GetString("cmu-logs-quiet") });
            _visibleEnd = first;
        }
        for (var i = _visibleEnd; i < end; i++)
        {
            var line = lines[i];
            var heading = new WrapContainer { SeparationOverride = 5, CrossSeparationOverride = 3 };
            var jump = new Button { Text = ClockTime(line.At, true) };
            jump.OnPressed += _ =>
            {
                _history.Browsing = null;
                SeekTime(line.At);
            };
            heading.AddChild(jump);
            var label = new RichTextLabel { VerticalAlignment = VAlignment.Center };
            label.SetMessage(ChatTitle(line.Kind, line.Channel), ChatTint(line.Kind, line.Accent) ?? Color.White);
            heading.AddChild(label);
            _lines.AddChild(heading);
            var text = new RichTextLabel { HorizontalExpand = true, Margin = new Thickness(5) };
            text.SetMessage(line.Text);
            _lines.AddChild(text);
        }
        _visibleEnd = end;
        _scrollHeard = true;
    }

    private void Browse(int? end)
    {
        _history.Browsing = end;
        _visibleEnd = -1;
        UpdateListening();
    }

    private void ScrollListening()
    {
        if (!_scrollHeard || !_hearing || _heard.Height <= 0)
            return;
        _heard.SetScrollValue(new Vector2(0, _history.Browsing == null ? _lines.Height : 0));
        _scrollHeard = false;
    }
}
