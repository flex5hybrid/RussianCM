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
internal sealed partial class CMUReplayPanel : BoxContainer
{
    private readonly CMUIncidentReplay _clip;
    private readonly SharedAdminLog _anchor;
    private readonly CMUIncidentMap _screen;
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
    private readonly int _forwardLimit;
    private readonly int _reverseLimit;
    private int _active = -1;
    private bool _scroll;
    private bool _playing;
    private int _follow;
    private float _speed = 1;
    private float _cursor;
    private float _carryMs;
    internal int Millis => (int) _cursor;
    internal bool Playing => _playing;
    internal int? ActiveEvent => _active >= 0 ? _clip.Cues[_active].Id : null;

    internal CMUReplayPanel(SharedAdminLog anchor, CMUIncidentScene? scene, CMUIncidentReplay clip, Action back,
        ViewSettings? settings = null, long? at = null, bool play = true, CMUReplayPanel? previous = null)
    {
        _anchor = anchor;
        var window = clip.Window;
        _screen = new CMUIncidentMap(window == null ? CMUIncidentScene.Width : CMUIncidentReplay.MapWidth)
            { VerticalExpand = true, SizeFlagsStretchRatio = 5 };
        if (window != null)
            scene = window.Scene;
        if (settings != null)
        {
            _speed = settings.Speed;
            _carryMs = settings.CarryMs;
            _follow = settings.Follow;
            _screen.ShowNames = settings.Names;
            _screen.ShowSpeech = settings.Speech;
            _screen.Actions = settings.Actions;
            _screen.ShowSubfloor = settings.Subfloor;
            _share = settings.Share;
            _hearing = settings.Hearing;
            _history = settings.History;
            _detached = settings.Detached;
            if (settings.Camera != null && window != null)
                Camera = new(window.Origin.Map, window.Origin.X, window.Origin.Y);
            _until = settings.Until;
            _direction = settings.Direction;
        }
        _clip = clip;
        Orientation = LayoutOrientation.Vertical;
        SeparationOverride = 6;
        Margin = new Thickness(10);

        var samples = clip.Tracks.SelectMany(track => track.Samples).ToArray();
        _start = window?.Start ?? Math.Min((int) clip.Cues[0].Millis, samples.Length == 0 ? 0 : samples.Min(s => s.Millis));
        _end = window?.End ?? Math.Max((int) clip.Cues[^1].Millis, samples.Length == 0 ? 0 : samples.Max(s => s.Millis));
        _forwardLimit = _end;
        _reverseLimit = _start;
        if (window != null && _follow > 0 && clip.Tracks.FirstOrDefault(t => t.Key == _follow) is { } followed)
        {
            // Ask for the next camera position while the tracked person is still in view.
            // Keep a margin for fast vehicles and load in either playback direction.
            foreach (var sample in followed.Samples)
            {
                const int margin = 5 * 32;
                const int far = CMUIncidentReplay.MapWidth * 32 - margin;
                if (sample.X >= margin && sample.Y >= margin && sample.X < far && sample.Y < far)
                    continue;
                if (sample.Millis > CMUIncidentReplay.SampleMs)
                    _forwardLimit = Math.Min(_forwardLimit, sample.Millis);
                else if (sample.Millis < -CMUIncidentReplay.SampleMs)
                    _reverseLimit = Math.Max(_reverseLimit, sample.Millis);
            }
        }
        var top = new WrapContainer { SeparationOverride = 6, CrossSeparationOverride = 4 };
        top.AddChild(MakeButton("cmu-logs-return", back));
        top.AddChild(_prev);
        _prev.OnPressed += _ => Step(-1);
        _play.OnPressed += _ => TogglePlay();
        top.AddChild(_play);
        _next.OnPressed += _ => Step(1);
        top.AddChild(_next);
        var rates = new[] { 0.25f, 0.5f, 1f, 2f, 4f, 8f };
        var speed = new OptionButton { ToolTip = Loc.GetString("cmu-logs-speed") };
        for (var i = 0; i < rates.Length; i++)
            speed.AddItem($"{rates[i]}×", i);
        speed.SelectId(Array.IndexOf(rates, _speed));
        speed.OnItemSelected += e =>
        {
            speed.SelectId(e.Id);
            _speed = rates[e.Id];
        };
        top.AddChild(speed);
        top.AddChild(MakeButton("cmu-logs-zero", JumpToIncident));
        top.AddChild(_clock);
        AddChild(top);
        if (window != null)
            AddRoundTimeline(window);

        var info = new RichTextLabel { HorizontalExpand = true };
        var status = Loc.GetString(samples.Length > 0 ? "cmu-logs-motion" :
            clip.Cues.Length > 0 ? "cmu-logs-actions-only" : "cmu-logs-empty");
        if (window != null && scene != null)
            status += " " + (window.SceneAt is { } time
                ? Loc.GetString("cmu-logs-scene-at", ("time", ClockTime(window.Center + time)))
                : Loc.GetString("cmu-logs-static"));
        if (window != null && (scene == null || scene.Coverage?.Contains(false) == true))
            status += " " + Loc.GetString("cmu-logs-coverage");
        if (window?.ReferenceTerrain == true)
            status += " " + Loc.GetString("cmu-logs-reference");
        if (clip.Limited || scene?.Truncated == true)
            status += " " + Loc.GetString("cmu-logs-capped");
        var p = window?.Origin ?? anchor.Points![0];
        var where = Loc.GetString("cmu-logs-map", ("map", p.Map), ("x", p.X), ("y", p.Y));
        info.SetMessage($"{scene?.Area}  {where}   ·   {status}", Color.FromHex("#AEC5D9"));
        AddChild(info);

        var readout = new RichTextLabel { HorizontalExpand = true };
        _screen.Describe += text => readout.SetMessage(text, Color.FromHex("#BED7E8"));
        _screen.SetEvent(anchor with { Points = [p] });
        if (settings != null)
        {
            var pan = settings.Pan;
            if (pan != null && settings.Camera != null && previous?._clip.Window is { } old && window != null)
            {
                // Rebase in screen coordinates, retaining the fractional tile and
                // any additional pixels dragged while the new scene was in flight.
                pan += new Vector2(old.Origin.X - p.X, p.Y - old.Origin.Y);
                if (Math.Abs(pan.Value.X - CMUIncidentReplay.MapWidth * 0.5f) > CMUIncidentReplay.MapWidth / 2f ||
                    Math.Abs(pan.Value.Y - CMUIncidentReplay.MapWidth * 0.5f) > CMUIncidentReplay.MapWidth / 2f)
                    pan = null;
            }
            _screen.SetZoom(settings.Zoom, pan);
        }
        _screen.SetScene(scene, previous?._screen);
        _screen.SetFlights(clip.Flights);
        _screen.SetFlashes(clip.Flashes);
        _screen.SetGround(clip.Ground);
        _screen.StartMotion(clip.Tracks, clip.Cues, window == null ? (short) 0 : window.SceneAt, Center);
        _screen.Panned += () =>
        {
            _detached = true;
            if (window != null)
                Camera = new(p.Map, p.X, p.Y);
        };
        if (window is { Live: true })
        {
            _screen.PanApproachingEdge += WarmCamera;
            _screen.PanReleased += MoveCamera;
        }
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
            var jump = new Button { Text = window == null ? Offset(cue.Millis) : ClockTime(window.Center + cue.Millis, true), ToolTip = Loc.GetString("cmu-logs-seek") };
            jump.OnPressed += _ => SeekCue(index);
            heading.AddChild(jump);
            var title = new RichTextLabel { VerticalAlignment = VAlignment.Center };
            title.SetMessage(cue.Chat == CMUChatKind.None ? AdminLogLabel.DisplayType(cue.Type.ToString()) :
                ChatTitle(cue.Chat, cue.Speech?.Channel), ChatTint(cue.Chat, cue.Speech?.Accent) ?? CueColor(cue));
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
        AddSidebar(settings?.Feed ?? true);
        AddChild(_body);

        var focusBar = new WrapContainer { SeparationOverride = 6, CrossSeparationOverride = 3 };
        if (clip.Tracks.Length > 0 || _follow != 0)
        {
            var focus = new OptionButton { MaxWidth = 175 };
            focus.AddItem(Loc.GetString("cmu-logs-wide"), 0);
            for (var i = 0; i < clip.Tracks.Length; i++)
                focus.AddItem(clip.Tracks[i].Name, i + 1);
            var selected = Array.FindIndex(clip.Tracks, t => t.Key == _follow);
            if (_follow != 0 && selected < 0)
            {
                selected = clip.Tracks.Length;
                focus.AddItem(Loc.GetString("cmu-logs-outside"), selected + 1);
            }
            focus.SelectId(selected + 1);
            focus.OnItemSelected += e =>
            {
                focus.SelectId(e.Id);
                if (e.Id > clip.Tracks.Length)
                    return;
                Follow(e.Id == 0 ? 0 : clip.Tracks[e.Id - 1].Key);
            };
            focusBar.AddChild(new Label { Text = Loc.GetString("cmu-logs-camera"), VerticalAlignment = VAlignment.Center });
            focusBar.AddChild(focus);
            _screen.FocusTrack += key =>
            {
                focus.SelectId(Array.FindIndex(clip.Tracks, track => track.Key == key) + 1);
                Follow(key);
            };
        }
        AddMapButtons(focusBar);
        AddChild(focusBar);
        AddChild(readout);
        if (_end > _start)
        {
            _marks = new Marks(clip.Cues, anchor.Id, _start, _end, SeekCue, Scrub)
                { SetHeight = 24, MouseFilter = MouseFilterMode.Stop, ToolTip = Loc.GetString("cmu-logs-marks") };
            AddChild(_marks);
            var transport = new BoxContainer { Orientation = LayoutOrientation.Horizontal, SeparationOverride = 8 };
            transport.AddChild(new Label { Text = ClockTime(Center + _start) });
            _slider.MinValue = _start;
            _slider.MaxValue = _end;
            _slider.OnGrabbed += _ => SetRunning(false);
            _slider.OnValueChanged += range => Scrub((int) range.Value);
            transport.AddChild(_slider);
            transport.AddChild(new Label { Text = ClockTime(Center + _end) });
            AddChild(transport);
        }

        _play.Disabled = _start == _end;
        SetRunning(play && !_play.Disabled);
        UpdateCursor(at == null ? _start : (int) (Math.Clamp(at.Value, Center + _start, Center + _end) - Center));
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
        _body.Orientation = availableSize.X >= 760 || availableSize.Y < 560
            ? LayoutOrientation.Horizontal : LayoutOrientation.Vertical;
        LayoutDivider();
        return base.MeasureOverride(availableSize);
    }

    private void SetRunning(bool play)
    {
        _playing = play;
        _play.Text = Loc.GetString(play ? "cmu-logs-pause" : "cmu-logs-play");
    }

    internal void TogglePlay()
    {
        if (_waiting)
        {
            EndRun();
            UpdateCursor(Millis);
            return;
        }
        if (!_playing && Millis == _end && _clip.Window == null)
            UpdateCursor(_start);
        SetRunning(!_playing && _start != _end);
    }

    internal void Scrub(int at)
    {
        EndRun();
        at = Math.Clamp(at, _start, _end);
        if (!SeekLevel(at))
            UpdateCursor(at);
    }

    internal void JumpToIncident()
    {
        EndRun();
        if (Camera != null)
        {
            Camera = null;
            _detached = false;
            _follow = 0;
            _history = new Transcript();
            _screen.SetZoom(0);
            RequestPage(0, false, 0);
            return;
        }
        var index = Array.FindIndex(_clip.Cues, c => c.Id == _anchor.Id);
        if (index >= 0)
            SeekCue(index);
        else if (_clip.Window != null)
        {
            _follow = 0;
            RequestPage(0, false, 0);
        }
    }

    private void SeekCue(int index)
    {
        if (index < 0 || index >= _clip.Cues.Length)
            return;
        EndRun();
        if (!SeekLevel(_clip.Cues[index].Millis))
            UpdateCursor(_clip.Cues[index].Millis, index);
    }

    private bool SeekLevel(int at)
    {
        if (_detached || _follow == 0 || _clip.Window is not { Crossings: { Length: > 0 } crossings } window)
            return false;
        var map = crossings[0].From;
        foreach (var crossing in crossings)
        {
            if (crossing.First > at)
                break;
            map = crossing.To;
        }
        if (map == window.Origin.Map)
            return false;
        RequestPage(Center + at, false, Center + at);
        return true;
    }

    internal void Step(int direction)
    {
        var target = _active + direction;
        if (direction < 0 && _active >= 0 && _clip.Cues[_active].Millis < Millis)
            target = _active;
        if (target < 0 || target >= _clip.Cues.Length)
        {
            if (_clip.Window != null)
                SeekTime(Center + (direction < 0 ? _start - 1 : _end + 1));
            return;
        }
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
        _prev.Disabled = (_clip.Window == null || Center + _start <= _clip.Window.First) &&
            (index < 0 || index == 0 && Millis == _clip.Cues[0].Millis);
        _next.Disabled = (_clip.Window == null || Center + _end >= _clip.Window.Last) && index == _clip.Cues.Length - 1;
        _slider.SetValueWithoutEvent(Millis);
        UpdateClock();
        UpdateListening();
        if (_marks != null)
            _marks.Cursor = Millis;
        if (_clip.Window is { } w && w.Last > w.First)
            _roundSlider.SetValueWithoutEvent((AbsoluteMillis - w.First) * 10000f / (w.Last - w.First));
        _screen.Seek(Millis, index < 0 ? null : _clip.Cues[index], _detached ? 0 : _follow);
        _outside.Text = _follow > 0 && !_detached && !_screen.FollowingInFrame ? Loc.GetString("cmu-logs-lost") : "";
    }

    internal void Advance(float seconds)
    {
        if (!_playing)
            return;
        var dir = _direction;
        var edge = dir > 0 ? _end : _start;
        var limit = dir > 0 ? _forwardLimit : _reverseLimit;
        if (!_detached && dir * (limit - _cursor) > 0)
            edge = limit;
        if (!_detached && _follow > 0 && _clip.Window is { Crossings: { } crossings } level)
        {
            foreach (var crossing in crossings)
            {
                if (dir > 0 && crossing.From == level.Origin.Map && crossing.First > _cursor)
                    edge = Math.Min(edge, crossing.First);
                if (dir < 0 && crossing.To == level.Origin.Map && crossing.Last < _cursor)
                    edge = Math.Max(edge, crossing.Last);
            }
        }
        var wanted = _cursor + dir * (seconds * 1000 * _speed + _carryMs);
        _carryMs = 0;
        var next = Math.Clamp(wanted,
            dir < 0 ? edge : _start, dir > 0 ? edge : _end);
        if (_until is { } until && dir * (next - (until - Center)) >= 0)
        {
            UpdateCursor(until - Center);
            EndRun();
            return;
        }
        var wasFollowing = _screen.FollowingInFrame;
        // A legacy, single-scene clip can stop on the incident for inspection.
        if (_clip.Window == null && _cursor < 0 && next >= 0)
        {
            JumpToIncident();
            return;
        }
        UpdateCursor(next);
        var window = _clip.Window;
        if (window == null)
        {
            if (next == edge)
                EndRun();
            return;
        }
        if (dir > 0 ? AbsoluteMillis >= window.Last : AbsoluteMillis <= window.First)
        {
            EndRun();
            return;
        }
        if (next != edge && _follow != 0 && !_detached && Math.Abs(Millis) > CMUIncidentReplay.SampleMs &&
            (_screen.FollowingAtEdge || wasFollowing && !_screen.FollowingInFrame && !_screen.HasMoreMotion(dir)))
        {
            RequestPage(AbsoluteMillis, true, AbsoluteMillis);
            return;
        }

        var offset = Math.Clamp(Center + (_follow == 0 ? dir * CMUIncidentReplay.PageStepMs : edge),
            window.First, window.Last);
        if (next == edge)
        {
            // Carry just the part of this playback frame beyond the seam. Waiting for the
            // network must never skip recorded time, even when running in reverse.
            _carryMs = Math.Abs(wanted - edge);
            RequestPage(offset, true, AbsoluteMillis);
            return;
        }
        var remaining = dir * (edge - _cursor);
        if (!_screen.Dragging && _prefetched != offset && remaining <= 1800 * _speed &&
            (_until == null || dir * (_until - Center - edge) > 0) &&
            (dir > 0 ? Center + edge < window.Last : Center + edge > window.First))
        {
            _prefetched = offset;
            PrefetchRequested?.Invoke(offset, _follow);
        }
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        ScrollListening();
        if (_scroll && !_hearing && _feed.Height > 0)
        {
            var y = _active < 0 ? 0 : _rows[_active].Position.Y;
            _feed.SetScrollValue(new Vector2(0, Math.Max(0, y - _feed.Height * 0.25f)));
            _scroll = false;
        }
        Advance(args.DeltaSeconds);
    }

    internal void Release() => _screen.ClearSprites();
}
