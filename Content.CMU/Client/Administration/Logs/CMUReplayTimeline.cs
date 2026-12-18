using System.Linq;
using System.Numerics;
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.Client.Administration.UI.Logs;

internal sealed partial class CMUReplayPanel
{
    internal sealed record ViewSettings(float Speed, int Follow, int Zoom, Vector2? Pan, bool Names,
        bool Speech, CMUIncidentMap.ActionDetail Actions, bool Subfloor, bool Feed, float Share, bool Hearing, bool Detached,
        int Direction, long? Until, Transcript History, CMUReplayCamera? Camera, float CarryMs);

    private readonly Slider _roundSlider = new() { MinValue = 0, MaxValue = 10000, HorizontalExpand = true };
    private readonly Marks? _marks;
    private long Center => _clip.Window?.Center ?? 0;
    internal long AbsoluteMillis => Center + Millis;
    internal ViewSettings Settings => new(_speed, _follow, _screen.ZoomSetting, _screen.Pan, _screen.ShowNames,
        _screen.ShowSpeech, _screen.Actions, _screen.ShowSubfloor, _side.Visible, _share, _hearing,
        _detached, _direction, _until, _history, Camera, _carryMs);
    internal event Action<long, int>? PrefetchRequested;
    internal event Action? CancelRequested;
    internal int Direction => _direction;
    internal long? Until => _until;
    private int _direction = 1;
    private long? _until;
    private long? _prefetched;
    private bool _waiting;
    private bool _detached;
    internal CMUReplayCamera? Camera { get; private set; }

    internal event Action<long, int, CMUReplayCamera>? PanPrefetchRequested;
    private CMUReplayCamera? _panAhead;

    private void WarmCamera(Vector2 shift)
    {
        if (_clip.Window is not { } window || _waiting || _panAhead != null || PanPrefetchRequested == null)
            return;
        var origin = window.Origin;
        var dx = (int) Math.Round(shift.X, MidpointRounding.AwayFromZero);
        var dy = (int) Math.Round(shift.Y, MidpointRounding.AwayFromZero);
        _panAhead = new(origin.Map, origin.X + dx, origin.Y - dy);
        _prefetched = null;
        PanPrefetchRequested(Center, _follow, _panAhead.Value);
    }

    internal void MoveCamera(Vector2 shift)
    {
        if (_clip.Window is not { } window || _waiting)
            return;
        var origin = window.Origin;
        var dx = (int) Math.Clamp(Math.Round(shift.X, MidpointRounding.AwayFromZero), -CMUIncidentReplay.MapWidth, CMUIncidentReplay.MapWidth);
        var dy = (int) Math.Clamp(Math.Round(shift.Y, MidpointRounding.AwayFromZero), -CMUIncidentReplay.MapWidth, CMUIncidentReplay.MapWidth);
        if (dx == 0 && dy == 0)
            return;
        _detached = true;
        var useBuffer = _panAhead is { } next && next.Map == origin.Map &&
            !_screen.NeedsScenery(shift - new Vector2(next.X - origin.X, origin.Y - next.Y));
        Camera = useBuffer ? _panAhead : new(origin.Map, origin.X + dx, origin.Y - dy);
        _screen.SetZoom(_screen.ViewSize, new Vector2(CMUIncidentReplay.MapWidth * 0.5f) + shift);
        _prefetched = null;
        _panAhead = null;
        RequestPage(useBuffer ? Center : AbsoluteMillis, _playing, AbsoluteMillis);
    }

    internal long EntryTime(long offset) => _follow != 0 ? offset :
        Center + (offset > Center ? _end : _start);
    internal event Action<long, bool, long?, int>? PageRequested;

    private string ClockTime(long offset, bool precise = false) =>
        _anchor.Date.AddMilliseconds(offset).ToLocalTime().ToString(precise ? "HH:mm:ss.fff" : "HH:mm:ss");

    private void AddRoundTimeline(CMUReplayWindow range)
    {
        var row = new BoxContainer { SeparationOverride = 5 };
        Button Run(string key, int minutes)
        {
            var button = MakeButton(key, () => PlayMinutes(minutes));
            button.ToolTip = Loc.GetString("cmu-logs-play-interval");
            return button;
        }
        row.AddChild(Run("cmu-logs-minus-five", -5));
        row.AddChild(Run("cmu-logs-minus-one", -1));
        row.AddChild(new Label { Text = ClockTime(range.First), VerticalAlignment = VAlignment.Center });
        long SliderTime() => range.First + (long) Math.Round((range.Last - range.First) * (_roundSlider.Value / 10000d));
        _roundSlider.ToolTip = Loc.GetString("cmu-logs-round-seek");
        _roundSlider.OnGrabbed += _ => SetRunning(false);
        _roundSlider.OnValueChanged += _ => _clock.Text = ClockTime(SliderTime(), true);
        _roundSlider.OnReleased += _ => SeekTime(SliderTime());
        row.AddChild(_roundSlider);
        row.AddChild(new Label { Text = ClockTime(range.Last), VerticalAlignment = VAlignment.Center });
        row.AddChild(Run("cmu-logs-plus-one", 1));
        row.AddChild(Run("cmu-logs-plus-five", 5));
        row.AddChild(MakeButton("cmu-logs-latest", () =>
        {
            EndRun();
            RequestPage(long.MaxValue, false, long.MaxValue);
        }));
        AddChild(row);
    }

    internal void PlayMinutes(int count)
    {
        if (_clip.Window is not { } range || count == 0)
            return;
        CancelWait();
        _carryMs = 0;
        var direction = Math.Sign(count);
        var from = _direction == direction && _until != null ? _until.Value : AbsoluteMillis;
        _direction = direction;
        _until = Math.Clamp(from + count * 60000L, range.First, range.Last);
        if (_until == AbsoluteMillis)
        {
            EndRun();
            return;
        }
        SetRunning(true);
        UpdateClock();
    }

    private void UpdateClock()
    {
        var text = ClockTime(AbsoluteMillis, true);
        if (_until is { } stop)
            text += $"  {(_direction < 0 ? "◀" : "▶")} {ClockTime(stop)}";
        _clock.Text = text;
    }

    private void CancelWait()
    {
        if (!_waiting)
            return;
        _waiting = false;
        _prefetched = null;
        CancelRequested?.Invoke();
    }

    private void EndRun()
    {
        CancelWait();
        _direction = 1;
        _carryMs = 0;
        _until = null;
        SetRunning(false);
        UpdateClock();
    }

    internal void Follow(int track)
    {
        _carryMs = 0;
        _detached = false;
        Camera = null;
        _panAhead = null;
        _screen.SetZoom(0);
        if (_follow != track)
            _history = new Transcript();
        _follow = track;
        if (_clip.Window == null)
            UpdateCursor(Millis);
        else
            RequestPage(AbsoluteMillis, _playing, AbsoluteMillis);
    }

    internal void SeekTime(long at)
    {
        if (_clip.Window is not { } range)
            return;
        EndRun();
        var time = Math.Clamp(at, range.First, range.Last);
        if (range.Live && at > range.Last)
            RequestPage(at, false, at);
        else if (time >= Center + _start && time <= Center + _end)
            Scrub((int) (time - Center));
        else
            RequestPage(time, false, time);
    }

    private void RequestPage(long offset, bool play, long at)
    {
        SetRunning(false);
        _waiting = true;
        _play.Text = Loc.GetString(play ? "cmu-logs-pause" : "cmu-logs-cancel-load");
        _outside.Text = Loc.GetString("cmu-logs-buffer");
        PageRequested?.Invoke(offset, play, at, _follow);
    }

    internal void LoadFailed()
    {
        _carryMs = 0;
        _waiting = false;
        _prefetched = null;
        SetRunning(false);
        _outside.Text = Loc.GetString("cmu-logs-load-failed");
    }

    internal void SelectLevel(int map)
    {
        if (_waiting || _clip.Window is not { Levels: { } levels } window ||
            map == window.Origin.Map || !levels.Any(level => level.Map == map))
            return;

        // Z-levels in one network share world X/Y. Keep zoom, the exact focus
        // point and the listening target while detaching the automatic camera.
        var pan = _screen.ViewCenter;
        _screen.SetZoom(_screen.ViewSize, pan);
        _detached = true;
        _panAhead = null;
        _prefetched = null;
        Camera = new(map, window.Origin.X, window.Origin.Y);
        RequestPage(AbsoluteMillis, _playing, AbsoluteMillis);
    }

    private void AddMapButtons(WrapContainer bar)
    {
        void Toggle(string key, bool value, Action<bool> apply)
        {
            var button = new Button { Text = Loc.GetString(key), ToggleMode = true, Pressed = value };
            button.OnToggled += args =>
            {
                apply(args.Pressed);
                _screen.SyncBubbles();
            };
            bar.AddChild(button);
        }
        bar.AddChild(MakeButton("cmu-logs-zoom-out", () => _screen.Zoom(-1)));
        bar.AddChild(MakeButton("cmu-logs-zoom-in", () => _screen.Zoom(1)));
        bar.AddChild(MakeButton("cmu-logs-fit", () =>
        {
            _screen.SetZoom(_clip.Window == null ? CMUIncidentScene.Width : CMUIncidentReplay.MapWidth);
            _screen.SyncBubbles();
        }));
        _expand.OnPressed += _ => Expand(_side.Visible);
        bar.AddChild(_expand);
        if (_clip.Window is { Levels: { Length: > 1 } levels } window)
        {
            var floors = new OptionButton { ToolTip = Loc.GetString("cmu-logs-z-level") };
            for (var i = 0; i < levels.Length; i++)
                floors.AddItem(Loc.GetString("cmu-logs-level", ("depth", levels[i].Depth)), i);
            floors.SelectId(Math.Max(0, Array.FindIndex(levels, level => level.Map == window.Origin.Map)));
            floors.OnItemSelected += args => SelectLevel(levels[args.Id].Map);
            bar.AddChild(floors);
        }
        if (_follow > 0)
            bar.AddChild(MakeButton("cmu-logs-locate", () => Follow(_follow)));
        Toggle("cmu-logs-names", _screen.ShowNames, value => _screen.ShowNames = value);
        Toggle("cmu-logs-bubbles", _screen.ShowSpeech, value => _screen.ShowSpeech = value);
        var actions = new OptionButton { ToolTip = Loc.GetString("cmu-logs-action-detail") };
        actions.AddItem(Loc.GetString("cmu-logs-key-actions"), (int) CMUIncidentMap.ActionDetail.Key);
        actions.AddItem(Loc.GetString("cmu-logs-all-actions"), (int) CMUIncidentMap.ActionDetail.All);
        actions.AddItem(Loc.GetString("cmu-logs-no-actions"), (int) CMUIncidentMap.ActionDetail.Off);
        actions.SelectId((int) _screen.Actions);
        actions.OnItemSelected += args =>
        {
            actions.SelectId(args.Id);
            _screen.Actions = (CMUIncidentMap.ActionDetail) args.Id;
            UpdateCursor(Millis);
        };
        bar.AddChild(actions);
        Toggle("cmu-logs-utilities", _screen.ShowSubfloor, value => _screen.ShowSubfloor = value);
        bar.AddChild(_outside);
    }

    // Three lanes keep a burst of shots from obscuring nearby dialogue or item use.
    private sealed class Marks(CMUReplayCue[] cues, int anchor, int start, int end, Action<int> jump, Action<int> seek)
        : Control
    {
        public int Cursor;
        private float X(int t) => Math.Clamp((t - start) / (float) (end - start) * PixelSize.X, 0, Math.Max(0, PixelSize.X - 3));
        private static int Lane(CMUReplayCue cue) => cue.Type == LogType.Chat ? 0 :
            CMULogGroups.Combat.Contains(cue.Type) ? 1 : 2;
        protected override void KeyBindDown(GUIBoundKeyEventArgs args)
        {
            base.KeyBindDown(args);
            if (args.Function != EngineKeyFunctions.UIClick || PixelSize.X < 1)
                return;
            var x = args.RelativePixelPosition.X;
            var lane = (int) (args.RelativePixelPosition.Y * 3 / PixelSize.Y);
            var best = -1;
            var distance = 8 * UIScale;
            for (var i = 0; i < cues.Length; i++)
            {
                var diff = Math.Abs(X(cues[i].Millis) - x);
                if (Lane(cues[i]) != lane || diff > distance)
                    continue;
                best = i;
                distance = diff;
            }
            if (best >= 0)
                jump(best);
            else
                seek(start + (int) ((end - start) * x / PixelSize.X));
            args.Handle();
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            var height = PixelSize.Y / 3f;
            for (var i = 0; i < 3; i++)
                handle.DrawRect(UIBox2.FromDimensions(new Vector2(0, i * height),
                    new Vector2(PixelSize.X, height - 1)), Color.FromHex("#101925"));
            foreach (var cue in cues)
            {
                var lane = Lane(cue);
                var color = lane switch
                {
                    0 => Color.FromHex("#7ADAC7"),
                    1 => Color.FromHex("#FF927C"),
                    _ => Color.FromHex("#A4C5FF"),
                };
                handle.DrawRect(UIBox2.FromDimensions(new Vector2(X(cue.Millis), lane * height),
                    new Vector2(4 * UIScale, height - 1)), cue.Id == anchor ? Color.Gold : color);
            }
            handle.DrawLine(new Vector2(X(Cursor), 0), new Vector2(X(Cursor), PixelSize.Y), Color.White);
        }
    }
}
