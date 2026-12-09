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

/// <summary>Communications strip in the game screen's reserved footer, sized in UI units.</summary>
internal sealed class VoiceChatHud : BoxContainer
{
    private const int CardGap = 6;
    private readonly IEntitySystemManager _systems = IoCManager.Resolve<IEntitySystemManager>();
    private readonly List<ActivityCard> _cards = new();
    private readonly List<VoiceChatSystem.Activity> _active = new();
    private VoiceHudPosition _position;
    private bool _compact;
    private float _reserved;
    private bool _clearCards;

    public VoiceChatHud()
    {
        MouseFilter = MouseFilterMode.Ignore;
        RectClipContent = true;
        SeparationOverride = CardGap;
        Margin = new Thickness(8, 3);
    }

    protected override void ExitedTree()
    {
        _clearCards = true;
        foreach (var card in _cards)
            card.Modulate = Color.White.WithAlpha(0f);
        base.ExitedTree();
    }

    public float Reserve(float screenHeight)
    {
        if (!_systems.TryGetEntitySystem<VoiceChatSystem>(out var voice) || !voice.Active || !voice.Available
            || voice.HudPosition == VoiceHudPosition.Off || screenHeight < 240)
        {
            return 0;
        }

        return voice.CompactHud ? 38 : 54;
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
        var reserve = Reserve(Parent?.Height ?? 0);
        if (_position != position || _compact != compact || _reserved != reserve)
        {
            _position = position;
            _compact = compact;
            _reserved = reserve;
            Parent?.InvalidateArrange();
        }

        var available = voice is { Active: true, Available: true } && _position != VoiceHudPosition.Off && Height > 0;
        _active.Clear();
        if (available && voice != null)
            _active.AddRange(voice.GetActivity());

        var preferredWidth = _compact ? 136f : 186f;
        var maxCards = Math.Clamp((int) ((Width + CardGap) / (preferredWidth + CardGap)), 1, 4);
        var cardWidth = MathF.Min(preferredWidth, Width);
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
        if (_active.Count > 0 && _active[0].Transmit && _cards.Count >= maxCards)
        {
            var last = _cards[^1];
            RemoveChild(last);
            _cards.RemoveAt(_cards.Count - 1);
        }

        foreach (var activity in _active)
        {
            if (_cards.Count >= maxCards)
                break;
            var card = new ActivityCard(voice!, activity, _compact) { SetWidth = cardWidth };
            _cards.Add(card);
            AddChild(card);
        }
    }

    protected override Vector2 ArrangeOverride(Vector2 finalSize)
    {
        var width = 0f;
        foreach (var card in _cards)
            width += card.SetWidth;
        width += Math.Max(0, _cards.Count - 1) * CardGap;
        var offset = _position switch
        {
            VoiceHudPosition.Left => 0f,
            VoiceHudPosition.Center => (finalSize.X - width) / 2f,
            _ => finalSize.X - width,
        };

        foreach (var card in _cards)
        {
            var cardWidth = card.SetWidth;
            var right = MathF.Min(finalSize.X, MathF.Max(0, offset + cardWidth));
            card.Arrange(new UIBox2(Math.Clamp(offset, 0, right), 0, right, finalSize.Y));
            offset += cardWidth + CardGap;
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
        private readonly VoiceChatSystem _voice;
        private readonly VoiceMuteButton _mute = new();
        private readonly SignalDisplay _signal = new() { MinWidth = 29, MinHeight = 10 };
        private float _opacity;
        private float _remaining = 0.18f;

        public VoiceChatSystem.Activity Activity { get; private set; }

        public ActivityCard(VoiceChatSystem voice, VoiceChatSystem.Activity activity, bool compact)
        {
            _voice = voice;
            MouseFilter = MouseFilterMode.Pass;
            RectClipContent = true;
            PanelOverride = _plate;
            Modulate = Color.White.WithAlpha(0f);
            var top = new BoxContainer
            {
                SeparationOverride = 5,
                Children = { _direction, _name, _signal, _mute },
            };
            var layout = new BoxContainer
            {
                Orientation = LayoutOrientation.Vertical,
                SeparationOverride = 1,
                Margin = new Thickness(5, 1),
                Children = { top, _channel },
            };
            AddChild(layout);
            _mute.OnPressed += _ =>
            {
                if (Activity.Transmit || !_voice.MayFadeActivity(Activity))
                    return;
                _voice.ToggleMute(Activity.Speaker);
                _mute.UpdateMuted(_voice.IsMuted(Activity.Speaker));
            };
            UpdateActivity(activity, compact);
        }

        public void UpdateActivity(VoiceChatSystem.Activity activity, bool compact)
        {
            Activity = activity;
            _mute.Visible = !activity.Transmit;
            if (_mute.Visible)
                _mute.UpdateMuted(_voice.IsMuted(activity.Speaker));
            var accent = activity.Route switch
            {
                VoiceRoute.Radio => Color.FromHex("#E7B369"),
                VoiceRoute.Hive => Color.FromHex("#C1A2F4"),
                _ => Color.FromHex("#83DCC1"),
            };
            var channel = activity.Channel.Length > 0 ? activity.Channel : Loc.GetString(activity.Route switch
            {
                VoiceRoute.Radio => "rucm-voice-radio",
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
