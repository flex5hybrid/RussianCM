using System.Linq;
using Content.Client.UserInterface.Controls;
using Content.Shared._RuCM.VoiceChat;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._RuCM.VoiceChat;

internal sealed class VoiceChatWindow : FancyWindow
{
    private readonly VoiceChatSystem _voice;
    private readonly Label _status = new();
    private readonly ProgressBar _meter = new() { MinValue = 0, MaxValue = 0.20f, MinHeight = 8 };
    private readonly OptionButton _device = new();
    private readonly OptionButton _channel = new();
    private readonly BoxContainer _speakers = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
    private readonly Button _check = new();
    private readonly Button _preview = new();
    private readonly Button _activate = new();
    private readonly Slider _pitch;
    private readonly Slider _formants;
    private readonly Slider _texture;
    private readonly Slider _gain;
    private readonly Dictionary<Guid, (BoxContainer Row, Label Name, Label Route)> _speakerRows = new();
    private readonly List<string> _deviceNames = new();
    private List<(string Id, string Name)> _channels = new();
    private VoicePresetId _editing;
    private double _refresh;

    public VoiceChatWindow(VoiceChatSystem voice)
    {
        _voice = voice;
        _editing = voice.CharacterPreset;
        Title = Loc.GetString("rucm-voice-title");
        MinSize = new System.Numerics.Vector2(490, 600);

        var content = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            Margin = new Thickness(10),
        };
        ContentsContainer.AddChild(new ScrollContainer
        {
            HScrollEnabled = false,
            Children = { content },
        });

        content.AddChild(_status);
        content.AddChild(_meter);
        _check.OnPressed += _ => voice.StartMicrophoneCheck();
        _preview.OnPressed += _ => voice.StartPreview(_editing);
        content.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _check, _preview },
        });
        content.AddChild(Row("rucm-voice-device", _device));
        _device.OnItemSelected += SelectDevice;
        FillDevices();

        var presets = new OptionButton();
        foreach (var id in Enum.GetValues<VoicePresetId>())
            presets.AddItem(Loc.GetString($"rucm-voice-preset-{id.ToString().ToLowerInvariant()}"), (int) id);
        presets.SelectId((int) _editing);
        presets.OnItemSelected += args =>
        {
            presets.SelectId(args.Id);
            _editing = (VoicePresetId) args.Id;
            FillSliders();
        };
        _activate.OnPressed += _ => voice.SelectPreset(_editing);
        _activate.Text = Loc.GetString("rucm-voice-use-preset");
        var reset = new Button { Text = Loc.GetString("rucm-voice-reset-preset") };
        reset.OnPressed += _ =>
        {
            voice.SetPreset(_editing, VoicePreset.Default(_editing));
            FillSliders();
            voice.SaveSettings();
        };
        content.AddChild(Row("rucm-voice-preset", presets));
        content.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _activate, reset },
        });
        _pitch = AddSlider(content, "rucm-voice-pitch", -7f, 5f, 0.1f, value => UpdatePreset(GetEdited() with { Pitch = value }));
        _formants = AddSlider(content, "rucm-voice-formants", -4f, 4f, 0.1f, value => UpdatePreset(GetEdited() with { Formants = value }));
        _texture = AddSlider(content, "rucm-voice-texture", 0, 0.85f, 0.01f, value => UpdatePreset(GetEdited() with { Texture = value }));
        _gain = AddSlider(content, "rucm-voice-gain", -12f, 12f, 0.5f, value => UpdatePreset(GetEdited() with { Gain = value }));
        FillSliders();

        var volume = AddSlider(content, "rucm-voice-volume", 0f, 1.5f, 0.01f, voice.SetVolume);
        volume.SetValueWithoutEvent(voice.Volume);

        content.AddChild(Row("rucm-voice-radio-channel", _channel));
        _channel.OnItemSelected += args =>
        {
            _channel.SelectId(args.Id);
            voice.RadioChannel = _channels[args.Id].Id;
        };
        content.AddChild(new Label { Text = Loc.GetString("rucm-voice-help") });
        content.AddChild(new Label { Text = Loc.GetString("rucm-voice-recent-speakers") });
        content.AddChild(_speakers);
        OnClose += voice.SaveSettings;
        Refresh();
    }

    private void FillDevices()
    {
        _deviceNames.Add("");
        _device.AddItem(Loc.GetString("rucm-voice-device-default"), 0);
        foreach (var name in _voice.GetDevices())
        {
            if (_deviceNames.Contains(name))
                continue;
            _device.AddItem(name, _deviceNames.Count);
            _deviceNames.Add(name);
        }
        var selected = _deviceNames.IndexOf(_voice.Device);
        if (selected == -1)
        {
            selected = _deviceNames.Count;
            _device.AddItem(Loc.GetString("rucm-voice-device-unavailable", ("name", _voice.Device)), selected);
            _deviceNames.Add(_voice.Device);
        }
        _device.SelectId(selected);
        _device.Disabled = !_voice.Available;
    }

    private void SelectDevice(OptionButton.ItemSelectedEventArgs args)
    {
        _device.SelectId(args.Id);
        _voice.SetDevice(_deviceNames[args.Id]);
    }

    private VoicePreset GetEdited() => _voice.GetPreset(_editing);

    private void UpdatePreset(VoicePreset preset) => _voice.SetPreset(_editing, preset);

    private void FillSliders()
    {
        var preset = GetEdited();
        _pitch.SetValueWithoutEvent(preset.Pitch);
        _formants.SetValueWithoutEvent(preset.Formants);
        _texture.SetValueWithoutEvent(preset.Texture);
        _gain.SetValueWithoutEvent(preset.Gain);
    }

    private static BoxContainer Row(string label, Control value) => new()
    {
        SeparationOverride = 8,
        Children =
        {
            new Label { Text = Loc.GetString(label), MinWidth = 180 },
            value,
        },
    };

    private static Slider AddSlider(BoxContainer parent, string label, float min, float max, float step, Action<float> onChanged)
    {
        var slider = new Slider { MinValue = min, MaxValue = max, MinWidth = 240, HorizontalExpand = true };
        slider.OnValueChanged += _ => onChanged(Math.Clamp(MathF.Round(slider.Value / step) * step, min, max));
        parent.AddChild(Row(label, slider));
        return slider;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        _meter.SetValueWithoutEvent(_voice.Level);
        _refresh += args.DeltaSeconds;
        if (_refresh < 0.25)
            return;

        _refresh = 0;
        Refresh();
    }

    private void Refresh()
    {
        _status.Text = Loc.GetString(!_voice.Available ? "rucm-voice-client-required" : _voice.Status);
        _check.Text = Loc.GetString(_voice.Checking ? "rucm-voice-stop" : "rucm-voice-check");
        _check.Disabled = !_voice.Available || !_voice.Active;
        _preview.Text = Loc.GetString(_voice.Previewing ? "rucm-voice-stop" : "rucm-voice-preview");
        _preview.Disabled = !_voice.Available;
        _activate.Disabled = _editing == _voice.HumanPreset || _editing is VoicePresetId.Yautja or VoicePresetId.Xeno;

        var latest = _voice.GetChannels();
        if (!_channels.SequenceEqual(latest))
        {
            _channels = latest;
            _channel.Clear();
            for (var i = 0; i < _channels.Count; i++)
                _channel.AddItem(_channels[i].Name, i);
            var selected = _channels.FindIndex(c => c.Id == _voice.RadioChannel);
            _channel.SelectId(Math.Max(0, selected));
            if (selected < 0)
                _voice.RadioChannel = "";
        }

        var recent = _voice.Speakers.OrderByDescending(pair => pair.Value.LastHeard).Take(12).ToArray();
        var visible = recent.Select(pair => pair.Key).ToHashSet();
        foreach (var id in _speakerRows.Keys.Where(id => !visible.Contains(id)).ToArray())
        {
            _speakers.RemoveChild(_speakerRows[id].Row);
            _speakerRows.Remove(id);
        }

        foreach (var (id, speaker) in recent)
        {
            var route = speaker.Route switch
            {
                VoiceRoute.Radio => speaker.Channel,
                VoiceRoute.Hive => Loc.GetString("rucm-voice-hive"),
                _ => Loc.GetString("rucm-voice-local"),
            };
            if (_speakerRows.TryGetValue(id, out var existing))
            {
                existing.Name.Text = speaker.Name;
                existing.Route.Text = route;
                continue;
            }

            var mute = new Button { Text = Loc.GetString(_voice.IsMuted(id) ? "rucm-voice-unmute" : "rucm-voice-mute") };
            mute.OnPressed += _ =>
            {
                _voice.ToggleMute(id);
                mute.Text = Loc.GetString(_voice.IsMuted(id) ? "rucm-voice-unmute" : "rucm-voice-mute");
            };
            var nameLabel = new Label { Text = speaker.Name, HorizontalExpand = true };
            var routeLabel = new Label { Text = route };
            var row = new BoxContainer
            {
                SeparationOverride = 6,
                Children = { nameLabel, routeLabel, mute },
            };
            _speakerRows.Add(id, (row, nameLabel, routeLabel));
            _speakers.AddChild(row);
        }
    }
}
