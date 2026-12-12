using System.Linq;
using Content.Client.UserInterface.Controls;
using Content.Shared._RuCM.VoiceChat;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._RuCM.VoiceChat;

internal sealed class RadioPanel : FancyWindow
{
    private readonly VoiceChatSystem _voice;
    private readonly EntityUid? _radio;
    private readonly Label _status = new();
    private readonly Label _net = new();
    private readonly Label _frequency = new();
    private readonly Label _channel = new() { ClipText = true };
    private readonly BoxContainer _bank = new() { Orientation = BoxContainer.LayoutOrientation.Vertical };
    private List<(string Id, string Name)> _channels = new();
    private float _refresh;

    public RadioPanel(VoiceChatSystem voice)
    {
        _voice = voice;
        _radio = voice.ActiveRadio;
        Title = Loc.GetString("rucm-panel");
        MinWidth = 310;
        var shell = new BoxContainer { Margin = new Thickness(10), SeparationOverride = 8,
            Orientation = BoxContainer.LayoutOrientation.Vertical };
        var casing = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat(Color.FromHex("#343C32"))
            {
                BorderColor = Color.FromHex("#20261E"),
                BorderThickness = new Thickness(5),
            },
        };
        casing.AddChild(shell);
        ContentsContainer.AddChild(casing);
        shell.AddChild(new Label { Text = "R-14     ▰ ▰ ▰ ▰ ▰ ▰ ▰ ▰     UHF", FontColorOverride = Color.FromHex("#CBD1BA") });
        var lcd = new PanelContainer
        {
            PanelOverride = new StyleBoxFlat(Color.FromHex("#B2C58E"))
            {
                BorderColor = Color.FromHex("#394236"),
                BorderThickness = new Thickness(4),
            },
        };
        var screen = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(12), SeparationOverride = 5 };
        foreach (var label in new[] { _status, _frequency, _channel, _net })
        {
            label.FontColorOverride = Color.FromHex("#182C20");
            screen.AddChild(label);
        }
        lcd.AddChild(screen);
        shell.AddChild(lcd);
        var dial = new BoxContainer { SeparationOverride = 6 };
        foreach (var step in new[] { -1, 0, 1 })
        {
            var key = new Button { Text = step == 0 ? "AUTO" : step < 0 ? "◀  CH" : "CH  ▶", HorizontalExpand = true };
            key.OnPressed += _ => Tune(step);
            dial.AddChild(key);
        }
        shell.AddChild(dial);
        shell.AddChild(new ScrollContainer { MaxHeight = 230, HScrollEnabled = false, Children = { _bank } });
        Refresh();
    }

    private void Tune(int step)
    {
        var count = _channels.Count - 1;
        if (count < 1)
            return;
        var current = _channels.FindIndex(c => c.Id == _voice.TunedChannel);
        var index = step == 0 ? 0 : (Math.Max(1, current) - 1 + step + count) % count + 1;
        _voice.SelectRadioChannel(_channels[index].Id);
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (_radio == null || _voice.ActiveRadio != _radio)
        {
            Close();
            return;
        }
        if ((_refresh -= args.DeltaSeconds) > 0)
            return;
        _refresh = 0.1f;
        Refresh();
    }

    private void Refresh()
    {
        var channels = _voice.GetChannels();
        var tuned = _voice.TunedChannel;
        if (!_channels.SequenceEqual(channels))
        {
            _channels = channels;
            _bank.RemoveAllChildren();
            for (var i = 1; i < channels.Count; i++)
            {
                var channel = channels[i];
                var key = new Button { Text = $"{i:00}   {channel.Name}" };
                key.OnPressed += _ => _voice.SelectRadioChannel(channel.Id);
                _bank.AddChild(key);
            }
        }
        var tx = _voice.Transmitting == VoiceRoute.Radio;
        var selected = _channels.FindIndex(c => c.Id == tuned);
        for (var i = 0; i < _bank.ChildCount; i++)
            _bank.Children[i].Modulate = i + 1 == selected ? Color.FromHex("#B2E98C") : Color.White;
        _status.Text = (tx ? "● TX" : "○ RX") + "    /    " + (_voice.Linked ? "HEADSET" : "SPK");
        _frequency.Text = _voice.Frequency;
        _channel.Text = selected > 0 ? $"CH {selected:00}    {_channels[selected].Name}" : "— — —";
        _net.Text = $"MEM  {_channels.Count - 1:00}     •     " + (_voice.RadioChannel == "" ? "AUTO" : "MAN");
    }
}
