using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client.Administration.UI.CustomControls;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.Administration.UI.Logs;

/// <summary>A clip has its own time cursor. Scrubbing never changes the staff member's original search.</summary>
internal sealed class CMUReplayPanel : BoxContainer
{
    private readonly CMUIncidentReplay _clip;
    private readonly SharedAdminLog _anchor;
    private readonly CMUIncidentMap _screen = new() { VerticalExpand = true, SizeFlagsStretchRatio = 5 };
    private readonly BoxContainer _body = new() { VerticalExpand = true, SeparationOverride = 8 };
    private readonly ScrollContainer _feed = new()
        { VerticalExpand = true, HorizontalExpand = true, HScrollEnabled = false, SizeFlagsStretchRatio = 3 };
    private readonly List<PanelContainer> _rows = new();
    private readonly Label _clock = new() { VerticalAlignment = VAlignment.Center, FontColorOverride = Color.LightBlue };
    private readonly Label _outside = new() { VerticalAlignment = VAlignment.Center, FontColorOverride = Color.Gold };
    private readonly Slider _slider = new() { HorizontalExpand = true, Rounded = true };
    private readonly Button _play = new();
    private readonly Button _prev = new() { Text = Loc.GetString("cmu-logs-prev") };
    private readonly Button _next = new() { Text = Loc.GetString("cmu-logs-next") };
    private readonly int _start;
    private readonly int _end;
    private int _active = -1;
    private bool _scroll;
    private bool _playing;
    private int _follow;
    private float _speed = 1;
    private float _cursor;
    private float _hold;
    internal int Millis => (int) _cursor;
    internal bool Playing => _playing;
    internal int? ActiveEvent => _active >= 0 ? _clip.Cues[_active].Id : null;

    internal CMUReplayPanel(SharedAdminLog anchor, CMUIncidentScene? scene, CMUIncidentReplay clip, Action back)
    {
        _anchor = anchor;
        _clip = clip;
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 6;
        Margin = new Thickness(10);

        var samples = clip.Tracks.SelectMany(track => track.Samples).ToArray();
        _start = Math.Min((int) clip.Cues[0].Millis, samples.Length == 0 ? 0 : samples.Min(s => s.Millis));
        _end = Math.Max((int) clip.Cues[^1].Millis, samples.Length == 0 ? 0 : samples.Max(s => s.Millis));
        var top = new WrapContainer { SeparationOverride = 6, CrossSeparationOverride = 4 };
        top.AddChild(MakeButton("cmu-logs-return", back));
        top.AddChild(_prev);
        _prev.OnPressed += _ => Step(-1);
        _play.OnPressed += _ => TogglePlay();
        top.AddChild(_play);
        _next.OnPressed += _ => Step(1);
        top.AddChild(_next);
        var rates = new[] { 0.5f, 1f, 2f, 4f };
        var speed = new OptionButton { ToolTip = Loc.GetString("cmu-logs-speed") };
        for (var i = 0; i < rates.Length; i++)
            speed.AddItem($"{rates[i]}×", i);
        speed.SelectId(1);
        speed.OnItemSelected += e =>
        {
            speed.SelectId(e.Id);
            _speed = rates[e.Id];
        };
        top.AddChild(speed);
        top.AddChild(MakeButton("cmu-logs-zero", JumpToIncident));
        top.AddChild(_clock);
        AddChild(top);

        var info = new RichTextLabel { HorizontalExpand = true };
        var status = Loc.GetString(samples.Length > 0 ? "cmu-logs-motion" :
            clip.Cues.Length > 1 ? "cmu-logs-actions-only" : "cmu-logs-one-event");
        if (clip.Limited)
            status += " " + Loc.GetString("cmu-logs-capped");
        var p = anchor.Points![0];
        var where = Loc.GetString("cmu-logs-map", ("map", p.Map), ("x", p.X), ("y", p.Y));
        info.SetMessage($"{scene?.Area}  {where}   ·   {status}", Color.FromHex("#AEC5D9"));
        AddChild(info);

        var readout = new RichTextLabel { HorizontalExpand = true };
        _screen.Describe += text => readout.SetMessage(text, Color.FromHex("#BED7E8"));
        _screen.SetEvent(anchor);
        _screen.SetScene(scene);
        _screen.StartMotion(clip.Tracks);
        _body.AddChild(_screen);
        var rows = new BoxContainer
        {
            Orientation = LayoutOrientation.Vertical,
            HorizontalExpand = true,
            SeparationOverride = 4,
        };
        for (var i = 0; i < clip.Cues.Length; i++)
        {
            var index = i;
            var cue = clip.Cues[i];
            var row = new PanelContainer { HorizontalExpand = true, MouseFilter = MouseFilterMode.Pass };
            var line = new BoxContainer { Orientation = LayoutOrientation.Vertical, SeparationOverride = 3, Margin = new Thickness(6) };
            var heading = new WrapContainer { SeparationOverride = 5, CrossSeparationOverride = 3 };
            var jump = new Button { Text = Offset(cue.Millis), ToolTip = Loc.GetString("cmu-logs-seek") };
            jump.OnPressed += _ => SeekCue(index);
            heading.AddChild(jump);
            var title = new RichTextLabel { VerticalAlignment = VAlignment.Center };
            title.SetMessage(AdminLogLabel.DisplayType(cue.Type.ToString()), CueColor(cue));
            heading.AddChild(title);
            line.AddChild(heading);
            var details = new RichTextLabel { HorizontalExpand = true };
            details.SetMessage(AdminLogLabel.CMUSummary(cue.Id == anchor.Id ? anchor.Message : cue.Message));
            line.AddChild(details);
            row.AddChild(line);
            rows.AddChild(row);
            _rows.Add(row);
            Highlight(i, false);
        }
        _feed.AddChild(rows);
        _body.AddChild(_feed);
        AddChild(_body);

        var focusBar = new WrapContainer { SeparationOverride = 6, CrossSeparationOverride = 3 };
        if (clip.Tracks.Length > 0)
        {
            var focus = new OptionButton { MaxWidth = 260 };
            focus.AddItem(Loc.GetString("cmu-logs-wide"), 0);
            for (var i = 0; i < clip.Tracks.Length; i++)
                focus.AddItem(clip.Tracks[i].Name, i + 1);
            focus.SelectId(0);
            focus.OnItemSelected += e =>
            {
                focus.SelectId(e.Id);
                _follow = e.Id == 0 ? 0 : clip.Tracks[e.Id - 1].Key;
                UpdateCursor(Millis);
            };
            focusBar.AddChild(new Label { Text = Loc.GetString("cmu-logs-camera"), VerticalAlignment = VAlignment.Center });
            focusBar.AddChild(focus);
            _screen.FocusTrack += key =>
            {
                _follow = key;
                focus.SelectId(Array.FindIndex(clip.Tracks, track => track.Key == key) + 1);
                UpdateCursor(Millis);
            };
            var names = new Button { Text = Loc.GetString("cmu-logs-names"), ToggleMode = true, Pressed = true };
            names.OnToggled += args => _screen.ShowNames = args.Pressed;
            focusBar.AddChild(names);
            focusBar.AddChild(_outside);
            AddChild(focusBar);
        }
        AddChild(readout);
        if (_end > _start)
        {
            AddChild(new Marks(clip.Cues, anchor.Id, _start, _end) { SetHeight = 10 });
            var transport = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 8 };
            transport.AddChild(new Label { Text = Offset(_start) });
            _slider.MinValue = _start;
            _slider.MaxValue = _end;
            _slider.OnGrabbed += _ => SetRunning(false);
            _slider.OnValueChanged += range => Scrub((int) range.Value);
            transport.AddChild(_slider);
            transport.AddChild(new Label { Text = Offset(_end) });
            AddChild(transport);
        }

        _play.Disabled = _start == _end;
        SetRunning(!_play.Disabled);
        UpdateCursor(_start);
    }

    private static Button MakeButton(string key, Action action)
    {
        var button = new Button { Text = Loc.GetString(key) };
        button.OnPressed += _ => action();
        return button;
    }

    private static string Offset(int ms) =>
        (ms / 1000f).ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) + "s";

    private static Color CueColor(CMUReplayCue cue) => cue.Impact switch
    {
        LogImpact.Extreme => Color.FromHex("#FF927C"),
        LogImpact.High => Color.FromHex("#FFCA71"),
        _ => Color.FromHex("#B4CADF"),
    };

    private void Highlight(int index, bool on)
    {
        var anchor = _clip.Cues[index].Id == _anchor.Id;
        _rows[index].PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex(on ? "#21415A" : "#19212D"),
            BorderColor = anchor ? Color.Gold : on ? Color.LightBlue : CueColor(_clip.Cues[index]),
            BorderThickness = new Thickness(anchor ? 5 : 2, on ? 1 : 0, on ? 1 : 0, on ? 1 : 0),
        };
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        _body.Orientation = availableSize.X >= 760 ? LayoutOrientation.Horizontal : LayoutOrientation.Vertical;
        return base.MeasureOverride(availableSize);
    }

    private void SetRunning(bool play)
    {
        _playing = play;
        _play.Text = Loc.GetString(play ? "cmu-logs-pause" : "cmu-logs-play");
    }

    internal void TogglePlay()
    {
        if (!_playing && Millis == _end)
            UpdateCursor(_start);
        SetRunning(!_playing && _start != _end);
    }

    internal void Scrub(int at)
    {
        SetRunning(false);
        _hold = 0;
        UpdateCursor(Math.Clamp(at, _start, _end));
    }

    internal void JumpToIncident() => SeekCue(Array.FindIndex(_clip.Cues, c => c.Id == _anchor.Id));

    private void SeekCue(int index)
    {
        if (index < 0 || index >= _clip.Cues.Length)
            return;
        SetRunning(false);
        _hold = 0;
        UpdateCursor(_clip.Cues[index].Millis, index);
    }

    internal void Step(int direction)
    {
        var target = _active + direction;
        if (direction < 0 && _active >= 0 && _clip.Cues[_active].Millis < Millis)
            target = _active;
        SeekCue(target);
    }

    private void UpdateCursor(float at, int? explicitCue = null)
    {
        _cursor = at;
        var index = explicitCue ?? Array.FindLastIndex(_clip.Cues, c => c.Millis <= Millis);
        if (_active != index)
        {
            if (_active >= 0)
                Highlight(_active, false);
            _active = index;
            if (_active >= 0)
                Highlight(_active, true);
            _scroll = true;
        }
        _prev.Disabled = index < 0 || index == 0 && Millis == _clip.Cues[0].Millis;
        _next.Disabled = index == _clip.Cues.Length - 1;
        _slider.SetValueWithoutEvent(Millis);
        _clock.Text = $"{_anchor.Date.AddMilliseconds(Millis).ToLocalTime():HH:mm:ss.fff}   {Offset(Millis)}";
        _screen.Seek(Millis, index < 0 ? null : _clip.Cues[index], _follow);
        _outside.Text = _follow > 0 && !_screen.FollowingInFrame ? Loc.GetString("cmu-logs-outside") : "";
    }

    internal void Advance(float seconds)
    {
        if (!_playing)
            return;
        if (_hold > 0)
        {
            _hold -= seconds;
            return;
        }

        var next = Math.Min(_end, _cursor + seconds * 1000 * _speed);
        if (_cursor < 0 && next >= 0)
        {
            UpdateCursor(0, Array.FindIndex(_clip.Cues, c => c.Id == _anchor.Id));
            _hold = 0.75f;
        }
        else
            UpdateCursor(next);
        if (Millis >= _end)
            SetRunning(false);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_scroll && _feed.Height > 0)
        {
            var y = _active < 0 ? 0 : _rows[_active].Position.Y;
            _feed.SetScrollValue(new Vector2(0, Math.Max(0, y - _feed.Height * 0.25f)));
            _scroll = false;
        }
        Advance(args.DeltaSeconds);
    }

    internal void Release() => _screen.ClearSprites();

    private sealed class Marks(CMUReplayCue[] cues, int anchor, int start, int end) : Control
    {
        protected override void Draw(DrawingHandleScreen handle)
        {
            foreach (var cue in cues)
            {
                var x = Math.Clamp((cue.Millis - start) / (float) (end - start) * PixelSize.X, 0, Math.Max(0, PixelSize.X - 3));
                var selected = cue.Id == anchor;
                handle.DrawRect(UIBox2.FromDimensions(new Vector2(x, selected ? 0 : 3),
                    new Vector2(selected ? 4 : 2, PixelSize.Y)), selected ? Color.Gold : CueColor(cue));
            }
        }
    }
}
