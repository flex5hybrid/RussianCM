using System.Linq;
using Content.Client.UserInterface.Controls;
using Content.Shared.CMU14.Radio;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Radio;

public sealed class CMUVoiceRadioBui(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    protected override void Open()
    {
        base.Open();
        var window = this.CreateWindow<CMUVoiceRadioWindow>();
        window.OnControl += channel => SendMessage(new CMUVoiceRadioBuiMessage(channel));
        window.Refresh += () => RefreshRadio(window);
        RefreshRadio(window);
    }

    private void RefreshRadio(CMUVoiceRadioWindow window)
    {
        if (!EntMan.TryGetComponent(Owner, out CMUVoiceRadioComponent? component))
            return;

        var system = EntMan.System<CMUVoiceRadioSystem>();
        var radio = (Owner, component);
        var channels = new List<(string Id, string Name)>();
        foreach (var preset in system.GetChannels(radio))
        {
            channels.Add((preset.ID, Loc.GetString(
                system.CanTransmit(radio, preset.ID) ? "rucm-voice-radio-preset" : "rucm-voice-radio-preset-receive",
                ("name", preset.LocalizedName), ("frequency", preset.Frequency.FormatMegahertz()))));
        }

        var selected = system.TryGetChannel(radio, out var channel) ? channel.ID : null;
        var model = Loc.GetString(component.Military ? "rucm-voice-radio-military" : "rucm-voice-radio-civilian");
        window.UpdateRadio(model, system.IsPowered(radio), selected, channels);
    }
}

public sealed class CMUVoiceRadioWindow : FancyWindow
{
    private readonly Label _display = new() { HorizontalExpand = true, ClipText = true };
    private readonly Button _power = new();
    private readonly Button _previous = new() { Text = "◀" };
    private readonly Button _next = new() { Text = "▶" };
    private readonly OptionButton _channel = new() { HorizontalExpand = true };
    private List<(string Id, string Name)> _channels = new();
    private int _selected = -1;
    private float _elapsed;

    public event Action<string?>? OnControl;
    public event Action? Refresh;

    public CMUVoiceRadioWindow()
    {
        Title = Loc.GetString("rucm-voice-radio-controls");
        MinWidth = 420;
        _previous.ToolTip = Loc.GetString("rucm-voice-radio-previous");
        _next.ToolTip = Loc.GetString("rucm-voice-radio-next");
        _power.OnPressed += _ => OnControl?.Invoke(null);
        _previous.OnPressed += _ => Step(-1);
        _next.OnPressed += _ => Step(1);
        _channel.OnItemSelected += args =>
        {
            if ((uint) args.Id < (uint) _channels.Count)
                OnControl?.Invoke(_channels[args.Id].Id);
        };

        ContentsContainer.AddChild(new PanelContainer
        {
            Margin = new Thickness(8),
            PanelOverride = new StyleBoxFlat(Color.FromHex("#182723"))
            {
                BorderColor = Color.FromHex("#639780"),
                BorderThickness = new Thickness(1),
            },
            Children =
            {
                new BoxContainer
                {
                    Orientation = BoxContainer.LayoutOrientation.Vertical,
                    Margin = new Thickness(10),
                    SeparationOverride = 8,
                    Children =
                    {
                        _display,
                        new BoxContainer
                        {
                            SeparationOverride = 6,
                            Children = { _power, _previous, _channel, _next },
                        },
                    },
                },
            },
        });
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _elapsed += args.DeltaSeconds;
        if (_elapsed < 0.25f)
            return;

        _elapsed = 0;
        Refresh?.Invoke();
    }

    public void UpdateRadio(string model, bool powered, string? selected, List<(string Id, string Name)> channels)
    {
        if (!_channels.SequenceEqual(channels))
        {
            _channels = channels;
            _channel.Clear();
            for (var i = 0; i < channels.Count; i++)
                _channel.AddItem(channels[i].Name, i);
        }

        _selected = channels.FindIndex(preset => preset.Id == selected);
        if (_selected >= 0)
            _channel.SelectId(_selected);

        _power.Text = Loc.GetString(powered ? "rucm-voice-radio-power-off" : "rucm-voice-radio-power-on");
        _channel.Disabled = !powered || channels.Count == 0;
        _previous.Disabled = _next.Disabled = !powered || channels.Count < 2;
        _display.FontColorOverride = powered ? Color.FromHex("#A5E6D2") : Color.FromHex("#B1BAB7");
        _display.Text = powered && _selected >= 0
            ? Loc.GetString("rucm-voice-radio-display", ("model", model), ("channel", _selected + 1))
            : Loc.GetString(powered ? "rucm-voice-radio-no-presets" : "rucm-voice-radio-powered-off");
    }

    private void Step(int direction)
    {
        if (_channels.Count == 0)
            return;

        var next = (Math.Max(0, _selected) + direction + _channels.Count) % _channels.Count;
        OnControl?.Invoke(_channels[next].Id);
    }
}
