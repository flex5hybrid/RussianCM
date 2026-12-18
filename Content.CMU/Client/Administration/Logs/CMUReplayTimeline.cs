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
        bool Speech, bool Actions, bool Subfloor, bool Feed);

    private readonly Slider _roundSlider = new() { MinValue = 0, MaxValue = 10000, HorizontalExpand = true };
    private readonly Marks? _marks;
    private long Center => _clip.Window?.Center ?? 0;
    internal long AbsoluteMillis => Center + Millis;
    internal ViewSettings Settings => new(_speed, _follow, _screen.ZoomSetting, _screen.Pan, _screen.ShowNames,
        _screen.ShowSpeech, _screen.ShowActions, _screen.ShowSubfloor, _feed.Visible);
    internal event Action<long, bool, long?, int>? PageRequested;

    private string ClockTime(long offset, bool precise = false) =>
        _anchor.Date.AddMilliseconds(offset).ToLocalTime().ToString(precise ? "HH:mm:ss.fff" : "HH:mm:ss");

    private void AddRoundTimeline(CMUReplayWindow range)
    {
        var row = new BoxContainer { SeparationOverride = 5 };
        row.AddChild(MakeButton("cmu-logs-minus-five", () => SkipMinutes(-5)));
        row.AddChild(MakeButton("cmu-logs-minus-one", () => SkipMinutes(-1)));
        row.AddChild(new Label { Text = ClockTime(range.First), VerticalAlignment = VAlignment.Center });
        long SliderTime() => range.First + (long) Math.Round((range.Last - range.First) * (_roundSlider.Value / 10000d));
        _roundSlider.ToolTip = Loc.GetString("cmu-logs-round-seek");
        _roundSlider.OnGrabbed += _ => SetRunning(false);
        _roundSlider.OnValueChanged += _ => _clock.Text = ClockTime(SliderTime(), true);
        _roundSlider.OnReleased += _ => SeekTime(SliderTime());
        row.AddChild(_roundSlider);
        row.AddChild(new Label { Text = ClockTime(range.Last), VerticalAlignment = VAlignment.Center });
        row.AddChild(MakeButton("cmu-logs-plus-one", () => SkipMinutes(1)));
        row.AddChild(MakeButton("cmu-logs-plus-five", () => SkipMinutes(5)));
        row.AddChild(MakeButton("cmu-logs-latest", () => RequestPage(long.MaxValue, false, long.MaxValue)));
        AddChild(row);
    }

    internal void SkipMinutes(int count) => SeekTime(AbsoluteMillis + count * 60000L);

    internal void SeekTime(long at)
    {
        if (_clip.Window is not { } range)
            return;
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
        _outside.Text = Loc.GetString("cmu-logs-buffer");
        PageRequested?.Invoke(offset, play, at, _follow);
    }

    internal void LoadFailed() => _outside.Text = Loc.GetString("cmu-logs-load-failed");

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
        Toggle("cmu-logs-event-list", _feed.Visible, value => _feed.Visible = value);
        Toggle("cmu-logs-names", _screen.ShowNames, value => _screen.ShowNames = value);
        Toggle("cmu-logs-bubbles", _screen.ShowSpeech, value => _screen.ShowSpeech = value);
        Toggle("cmu-logs-effects", _screen.ShowActions, value => _screen.ShowActions = value);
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
