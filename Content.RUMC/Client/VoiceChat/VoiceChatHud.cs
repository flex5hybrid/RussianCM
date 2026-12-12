using System.Numerics;
using Content.Shared._RuCM.VoiceChat;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._RuCM.VoiceChat;

internal enum VoiceHudPosition
{
    Left,
    Center,
    Right,
    Off,
}

internal sealed class VoiceChatHud : Control
{
    private const int CardGap = 6;
    private readonly IEntitySystemManager _systems = IoCManager.Resolve<IEntitySystemManager>();
    private readonly List<ActivityCard> _cards = new();
    private readonly List<VoiceChatSystem.Activity> _active = new();
    private VoiceHudPosition _position;
    private bool _compact;
    private readonly Button _radio = new() { Text = "◉  RF" };
    private readonly Button _speech = new();
    private RadioPanel? _panel;
    private bool _clearCards;

    public VoiceChatHud()
    {
        MouseFilter = MouseFilterMode.Ignore;
        RectClipContent = true;
        AddChild(_speech);
        AddChild(_radio);
        _speech.OnPressed += _ =>
        {
            if (_systems.TryGetEntitySystem<VoiceChatSystem>(out var voice))
                voice.Speech = (SpeechLevel) (((int) voice.Speech + 1) % 3);
        };
        _radio.OnPressed += _ =>
        {
            if (!_systems.TryGetEntitySystem<VoiceChatSystem>(out var voice))
                return;
            if (_panel is { IsOpen: true })
                _panel.Close();
            else
            {
                _panel = new RadioPanel(voice);
                _panel.OpenCentered();
            }
        };
    }

    protected override void ExitedTree()
    {
        _panel?.Close();
        _clearCards = true;
        foreach (var card in _cards)
            card.Modulate = Color.White.WithAlpha(0f);
        base.ExitedTree();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_clearCards)
        {
            _clearCards = false;
            foreach (var existing in _cards)
                RemoveChild(existing);
            _cards.Clear();
        }

        var voice = _systems.TryGetEntitySystem<VoiceChatSystem>(out var system) ? system : null;
        var position = voice?.HudPosition ?? VoiceHudPosition.Off;
        var compact = voice?.CompactHud ?? false;
        var available = voice is { Active: true } && (voice.Available || voice.BrowserReady) && Height > 0;
        _radio.Visible = voice?.ActiveRadio != null;
        _speech.Visible = available && voice?.Available == true;
        if (voice != null)
            _speech.Text = Loc.GetString($"rucm-speech-{voice.Speech.ToString().ToLowerInvariant()}");
        if (_position != position || _compact != compact)
        {
            _position = position;
            _compact = compact;
            InvalidateArrange();
        }
        available &= position != VoiceHudPosition.Off;
        _active.Clear();
        if (available && voice != null)
            _active.AddRange(voice.GetActivity());

        var maxCards = Math.Clamp((int) ((Height - 36) / (_compact ? 38 : 54)), 0, 4);
        var cardWidth = Width;
        var elapsed = args.DeltaSeconds;
        for (var index = _cards.Count - 1; index >= 0; index--)
        {
            var card = _cards[index];
            var match = _active.FindIndex(activity => activity.Speaker == card.Activity.Speaker);
            if (match >= 0)
            {
                card.UpdateActivity(_active[match], _compact);
                _active.RemoveAt(match);
            }

            var retain = match >= 0 || (voice?.MayFadeActivity(card.Activity) ?? false);
            if (!available || index >= maxCards || !retain || !card.Advance(elapsed, match >= 0))
            {
                RemoveChild(card);
                _cards.RemoveAt(index);
                continue;
            }
            card.SetWidth = cardWidth;
        }

        // TX owns a slot even when every RX position is occupied.
        if (maxCards > 0 && _active.Count > 0 && _active[0].Transmit && _cards.Count >= maxCards)
        {
            var last = _cards[^1];
            RemoveChild(last);
            _cards.RemoveAt(_cards.Count - 1);
        }

        foreach (var activity in _active)
        {
            if (_cards.Count >= maxCards)
                break;
            var card = new ActivityCard(activity, _compact, voice!) { SetWidth = cardWidth };
            _cards.Add(card);
            AddChild(card);
        }
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var split = MathF.Max(0, finalSize.X - 68);
        _speech.Arrange(new UIBox2(0, 0, split, 30));
        _radio.Arrange(new UIBox2(split + 3, 0, MathF.Max(split + 3, finalSize.X), 30));
        var top = 36f;
        var height = _compact ? 32f : 48f;
        foreach (var card in _cards)
        {
            card.Arrange(new UIBox2(0, top, finalSize.X, top + height));
            top += height + CardGap;
        }
        return finalSize;
    }

    private sealed class ActivityCard : PanelContainer
    {
        private readonly StyleBoxFlat _plate = new(Color.FromHex("#10191C"))
        {
            BorderThickness = new Thickness(3, 1, 1, 1),
        };
        private readonly Label _name = new() { ClipText = true, HorizontalExpand = true };
        private readonly Label _channel = new() { ClipText = true, HorizontalExpand = true };
        private readonly Label _direction = new();
        private readonly SignalDisplay _signal = new() { MinWidth = 29, MinHeight = 10 };
        private readonly VoiceChatSystem _voice;
        private readonly VoiceMuteButton? _mute;
        private float _opacity;
        private float _remaining = 0.18f;

        public VoiceChatSystem.Activity Activity { get; private set; }

        public ActivityCard(VoiceChatSystem.Activity activity, bool compact, VoiceChatSystem voice)
        {
            _voice = voice;
            MouseFilter = MouseFilterMode.Pass;
            RectClipContent = true;
            PanelOverride = _plate;
            Modulate = Color.White.WithAlpha(0f);
            var top = new BoxContainer
            {
                SeparationOverride = 5,
                Children = { _direction, _name, _signal },
            };
            if (!activity.Transmit)
            {
                var mute = new VoiceMuteButton();
                _mute = mute;
                mute.OnPressed += _ =>
                {
                    voice.ToggleMute(Activity.Speaker);
                    mute.SetMuted(voice.IsMuted(Activity.Speaker));
                };
                top.AddChild(mute);
            }
            var layout = new BoxContainer
            {
                Orientation = BoxContainer.LayoutOrientation.Vertical,
                SeparationOverride = 1,
                Margin = new Thickness(5, 1),
                Children = { top, _channel },
            };
            AddChild(layout);
            UpdateActivity(activity, compact);
        }

        public void UpdateActivity(VoiceChatSystem.Activity activity, bool compact)
        {
            Activity = activity;
            _mute?.SetMuted(_voice.IsMuted(activity.Speaker));
            var accent = activity.Route switch
            {
                VoiceRoute.Radio => Color.FromHex("#E7B369"),
                VoiceRoute.Hive => Color.FromHex("#C1A2F4"),
                _ => Color.FromHex("#83DCC1"),
            };
            var channel = activity.Channel.Length > 0 ? activity.Channel : Loc.GetString(activity.Route switch
            {
                VoiceRoute.Radio => "rucm-voice-radio",
                VoiceRoute.Ooc => "rucm-ooc-label",
                VoiceRoute.Hive => "rucm-voice-hive",
                _ => "rucm-voice-local",
            });

            _plate.BorderColor = accent;
            _direction.FontColorOverride = accent;
            _direction.Text = activity.Transmit ? "TX" : "RX";
            _name.Text = compact ? $"{activity.Name} · {channel}" : activity.Name;
            _channel.Visible = !compact;
            _channel.Text = channel;
            _channel.FontColorOverride = accent;
            _signal.Route = activity.Route;
            _signal.Accent = accent;
            _signal.Target = Math.Clamp((VoiceSignalLevel.MeasureLevelDbfs(activity.Level) + 57f) / 49f, 0f, 1f);
            _remaining = 0.18f;
        }

        public bool Advance(float elapsed, bool speaking)
        {
            if (!speaking)
                _remaining -= elapsed;
            var live = speaking || _remaining > 0;
            _opacity = Math.Clamp(_opacity + elapsed * (live ? 8f : -4f), 0f, 1f);
            Modulate = Color.White.WithAlpha(_opacity);
            _signal.Animate(elapsed, speaking);
            return live || _opacity > 0;
        }
    }

    private sealed class SignalDisplay : Control
    {
        private float _level;
        public float Target;
        public VoiceRoute Route;
        public Color Accent;

        public void Animate(float elapsed, bool speaking)
        {
            var target = speaking ? Target : 0f;
            _level += (target - _level) * (1f - MathF.Exp(-elapsed * (target > _level ? 19f : 8f)));
        }

        protected override void Draw(DrawingHandleScreen handle)
        {
            base.Draw(handle);
            var scale = UIScale;
            var mid = PixelSize.Y / 2f;
            var start = new Vector2(0, mid - 4 * scale);
            var end = new Vector2(8 * scale, mid + 4 * scale);
            switch (Route)
            {
                case VoiceRoute.Radio:
                    handle.DrawLine(new Vector2(4 * scale, start.Y), new Vector2(4 * scale, end.Y), Accent);
                    handle.DrawLine(start, new Vector2(4 * scale, mid), Accent);
                    handle.DrawLine(new Vector2(end.X, start.Y), new Vector2(4 * scale, mid), Accent);
                    break;
                case VoiceRoute.Hive:
                    handle.DrawLine(new Vector2(end.X / 2, start.Y), new Vector2(end.X, mid), Accent);
                    handle.DrawLine(new Vector2(end.X, mid), new Vector2(end.X / 2, end.Y), Accent);
                    handle.DrawLine(new Vector2(end.X / 2, end.Y), new Vector2(0, mid), Accent);
                    handle.DrawLine(new Vector2(0, mid), new Vector2(end.X / 2, start.Y), Accent);
                    break;
                default:
                    handle.DrawRect(new UIBox2(scale, mid - 3 * scale, 6 * scale, mid + scale), Accent);
                    handle.DrawLine(new Vector2(3 * scale, mid + scale), new Vector2(3 * scale, end.Y), Accent);
                    break;
            }
            for (var bar = 0; bar < 5; bar++)
            {
                var x = (11 + bar * 3.45f) * scale;
                var height = (3 + bar * 1.3f) * scale;
                var color = _level * 5 > bar ? Accent : Accent.WithAlpha(0.18f);
                handle.DrawRect(new UIBox2(x, end.Y - height, x + 2 * scale, end.Y), color);
            }
        }
    }
}
