using System.Globalization;
using System.Linq;
using Content.Client.UserInterface.Controls;
using Content.Shared._RuCM.VoiceChat;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._RuCM.VoiceChat;

internal sealed class VoiceChatWindow : FancyWindow
{
    private readonly VoiceChatSystem _voice;
    private readonly Label _status = new() { ClipText = true, Margin = new Thickness(10, 5) };
    private readonly TabContainer _tabs = new() { VerticalExpand = true, HorizontalExpand = true };
    private readonly ProgressBar _rms = Meter(Color.FromHex("#82DABF"));
    private readonly ProgressBar _peak = Meter(Color.FromHex("#E7B369"));
    private readonly Label _levels = new();
    private readonly Label _clipping = new() { FontColorOverride = Color.FromHex("#FF7E73") };
    private readonly Label _diagnostics = new();
    private float _clipHold;
    private readonly OptionButton _device = new();
    private readonly OptionButton _channel = new() { HorizontalExpand = true };
    private readonly Button _previousChannel = new() { Text = "◀" };
    private readonly Button _nextChannel = new() { Text = "▶" };
    private readonly Button _radioPower = new();
    private readonly Label _radioDisplay = new() { HorizontalExpand = true, ClipText = true };
    private readonly BoxContainer _speakers = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
    private readonly Button _check = new();
    private readonly Button _preview = new();
    private readonly Button _previewRaw = new();
    private readonly Button _studioPreview = new();
    private readonly Button _recordSample = new();
    private readonly Button _playSample = new();
    private readonly Label _sampleStatus = new();
    private readonly Button _activate = new();
    private readonly Slider _pitch;
    private readonly Slider _formants;
    private readonly Slider _texture;
    private readonly Slider _gain;
    private readonly Slider[] _eq = new Slider[VoiceEq.BandCount];
    private readonly Label[] _bandReadings = new Label[VoiceEq.BandCount];
    private readonly Label _spectrumAdvice = new() { FontColorOverride = Color.FromHex("#A5E6D2") };
    private readonly Dictionary<Guid, (BoxContainer Row, Label Name, Label Route, VoiceMuteButton Mute)> _speakerRows = new();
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

        ContentsContainer.AddChild(new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Children = { _status, _tabs },
        });
        var studio = AddTab(_tabs, "rucm-voice-tab-studio");
        var input = AddTab(_tabs, "rucm-voice-tab-input");
        var comms = AddTab(_tabs, "rucm-voice-tab-comms");
        input.AddChild(Row("rucm-voice-meter-rms", _rms));
        input.AddChild(Row("rucm-voice-meter-peak", _peak));
        input.AddChild(new BoxContainer { SeparationOverride = 8, Children = { _levels, _clipping } });
        input.AddChild(_diagnostics);

        _check.OnPressed += _ => voice.StartMicrophoneCheck();
        _preview.OnPressed += _ => voice.StartPreview(_editing, raw: false);
        _previewRaw.OnPressed += _ => voice.StartPreview(_editing, raw: true);
        input.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _check, _previewRaw, _preview },
        });

        var inputGain = AddSlider(input, "rucm-voice-input-gain", -18f, 24f, 0.5f, voice.SetInputGain);
        inputGain.SetValueWithoutEvent(voice.InputGain);
        input.AddChild(Toggle("rucm-voice-auto-gain", voice.AutomaticGain, voice.SetAutomaticGain));
        input.AddChild(Toggle("rucm-voice-noise-suppression", voice.NoiseSuppression, voice.SetNoiseSuppression));

        input.AddChild(Row("rucm-voice-device", _device));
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
        studio.AddChild(Row("rucm-voice-preset", presets));
        studio.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _activate, reset },
        });
        _pitch = AddSlider(studio, "rucm-voice-pitch", -7f, 5f, 0.1f, value => UpdatePreset(GetEdited() with { Pitch = value }));
        _formants = AddSlider(studio, "rucm-voice-formants", -4f, 4f, 0.1f, value => UpdatePreset(GetEdited() with { Formants = value }));
        _texture = AddSlider(studio, "rucm-voice-texture", 0, 0.85f, 0.01f, value => UpdatePreset(GetEdited() with { Texture = value }));
        _gain = AddSlider(studio, "rucm-voice-gain", -12f, 12f, 0.5f, value => UpdatePreset(GetEdited() with { Gain = value }));

        _recordSample.OnPressed += _ =>
        {
            voice.ToggleSampleRecording();
            RefreshSampleControls();
        };
        _playSample.OnPressed += _ =>
        {
            voice.ToggleSamplePlayback(_editing);
            RefreshSampleControls();
        };
        _playSample.ToolTip = Loc.GetString("rucm-voice-sample-play-tooltip");
        studio.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _recordSample, _playSample, _studioPreview },
        });
        studio.AddChild(_sampleStatus);

        _studioPreview.OnPressed += _ => voice.StartPreview(_editing, raw: false);
        studio.AddChild(new Label
        {
            Text = Loc.GetString("rucm-voice-eq-title"),
            FontColorOverride = Color.FromHex("#A5E6D2"),
        });
        studio.AddChild(_spectrumAdvice);
        for (var i = 0; i < _eq.Length; i++)
        {
            var band = i;
            var reading = _bandReadings[i] = new Label { MinWidth = 92 };
            var slider = _eq[i] = new Slider { MinValue = -12, MaxValue = 12, HorizontalExpand = true };
            slider.ToolTip = Loc.GetString($"rucm-voice-eq-band-{band}");
            slider.OnValueChanged += _ =>
            {
                var preset = GetEdited();
                UpdatePreset(preset with { Eq = preset.Eq.WithBand(band, MathF.Round(slider.Value * 2) / 2) });
                RefreshSpectrum();
            };
            studio.AddChild(new BoxContainer
            {
                SeparationOverride = 8,
                Children = {
                    new Label { MinWidth = 72, Text = Loc.GetString("rucm-voice-eq-frequency", ("hz", VoiceEq.Frequency(i))) },
                    slider, reading,
                },
            });
        }

        var guide = new Label { Text = Loc.GetString("rucm-voice-eq-guide") };
        studio.AddChild(guide);
        FillSliders();

        var volume = AddSlider(comms, "rucm-voice-volume", 0f, 1.5f, 0.01f, voice.SetVolume);
        volume.SetValueWithoutEvent(voice.Volume);

        _previousChannel.ToolTip = Loc.GetString("rucm-voice-radio-previous");
        _nextChannel.ToolTip = Loc.GetString("rucm-voice-radio-next");
        _previousChannel.OnPressed += _ => StepChannel(-1);
        _nextChannel.OnPressed += _ => StepChannel(1);
        _radioPower.OnPressed += _ => voice.ToggleRadioPower();
        _channel.OnItemSelected += args =>
        {
            if ((uint) args.Id < (uint) _channels.Count)
                voice.SetRadioChannel(_channels[args.Id].Id);
        };
        comms.AddChild(new PanelContainer
        {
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
                    Margin = new Thickness(9, 5),
                    SeparationOverride = 5,
                    Children =
                    {
                        _radioDisplay,
                        new BoxContainer
                        {
                            SeparationOverride = 6,
                            Children = { _radioPower, _previousChannel, _channel, _nextChannel },
                        },
                    },
                },
            },
        });

        var hud = new OptionButton();
        hud.AddItem(Loc.GetString("rucm-voice-hud-left"), (int) VoiceHudPosition.Left);
        hud.AddItem(Loc.GetString("rucm-voice-hud-center"), (int) VoiceHudPosition.Center);
        hud.AddItem(Loc.GetString("rucm-voice-hud-right"), (int) VoiceHudPosition.Right);
        hud.AddItem(Loc.GetString("rucm-voice-hud-off"), (int) VoiceHudPosition.Off);
        hud.SelectId((int) voice.HudPosition);
        hud.OnItemSelected += args =>
        {
            hud.SelectId(args.Id);
            voice.SetHudPosition((VoiceHudPosition) args.Id);
        };
        comms.AddChild(Row("rucm-voice-hud-position", hud));
        comms.AddChild(Toggle("rucm-voice-hud-compact", voice.CompactHud, voice.SetCompactHud));
        comms.AddChild(new Label { Text = Loc.GetString("rucm-voice-help") });
        comms.AddChild(new Label { Text = Loc.GetString("rucm-voice-recent-speakers") });
        comms.AddChild(_speakers);
        OnClose += voice.SaveSettings;
        Refresh();
    }

    public void ShowMicrophone() => _tabs.CurrentTab = 1;

    private static BoxContainer AddTab(TabContainer tabs, string title)
    {
        var content = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            Margin = new Thickness(10),
        };
        tabs.AddChild(new ScrollContainer { HScrollEnabled = false, Children = { content } });
        tabs.SetTabTitle(tabs.ChildCount - 1, Loc.GetString(title));
        return content;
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
        for (var i = 0; i < _eq.Length; i++)
            _eq[i].SetValueWithoutEvent(preset.Eq[i]);
        RefreshSpectrum();
    }

    private static CheckBox Toggle(string label, bool value, Action<bool> onChanged)
    {
        var check = new CheckBox { Text = Loc.GetString(label), Pressed = value };
        check.OnToggled += args => onChanged(args.Pressed);
        return check;
    }

    private static ProgressBar Meter(Color color) => new()
    {
        MinValue = -65f,
        MaxValue = 0f,
        MinHeight = 7,
        HorizontalExpand = true,
        ForegroundStyleBoxOverride = new StyleBoxFlat(color),
    };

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
        var input = _voice.Diagnostics.Input;
        _rms.SetValueWithoutEvent(input.RmsDbfs);
        _peak.SetValueWithoutEvent(input.PeakDbfs);
        _clipHold = input.Clipped ? 0.75f : MathF.Max(0, _clipHold - args.DeltaSeconds);
        _clipping.Visible = _clipHold > 0;
        _refresh += args.DeltaSeconds;
        if (_refresh < 0.25)
            return;

        _refresh = 0;
        Refresh();
    }

    private void Refresh()
    {
        _status.Visible = !_voice.Available || _voice.Status != "rucm-voice-status-idle";
        _status.Text = Loc.GetString(!_voice.Available ? "rucm-voice-client-required" : _voice.Status);
        var stats = _voice.Diagnostics;
        var culture = CultureInfo.CurrentCulture;
        _levels.Text = Loc.GetString("rucm-voice-level-reading",
            ("rms", stats.Input.RmsDbfs.ToString("F1", culture)),
            ("peak", stats.Input.PeakDbfs.ToString("F1", culture)),
            ("output", stats.Output.RmsDbfs.ToString("F1", culture)));
        _clipping.Text = Loc.GetString("rucm-voice-clipping");
        _diagnostics.Text = Loc.GetString("rucm-voice-diagnostics",
            ("overflows", stats.Overflows), ("drops", stats.DroppedFrames),
            ("queue", stats.QueueMilliseconds.ToString("F0", culture)),
            ("dsp", stats.ProcessingMilliseconds.ToString("F1", culture)),
            ("max", stats.PeakProcessingMilliseconds.ToString("F1", culture)));
        _check.Text = Loc.GetString(_voice.Checking ? "rucm-voice-stop" : "rucm-voice-check");
        _check.Disabled = !_voice.Available || !_voice.Active;
        _preview.Text = Loc.GetString(_voice.Previewing && !_voice.PreviewRaw ? "rucm-voice-stop" : "rucm-voice-preview");
        _previewRaw.Text = Loc.GetString(_voice.PreviewRaw ? "rucm-voice-stop" : "rucm-voice-preview-raw");
        _studioPreview.Text = _preview.Text;
        _preview.Disabled = _previewRaw.Disabled = _studioPreview.Disabled = !_voice.Available;
        _activate.Disabled = _editing == _voice.HumanPreset || _editing is VoicePresetId.Yautja or VoicePresetId.Xeno;
        RefreshSampleControls();
        RefreshSpectrum();

        RefreshRadio();

        var recent = _voice.Speakers.OrderByDescending(pair => pair.Value.LastHeard).Take(12).ToArray();
        var visible = recent.Select(pair => pair.Key).ToHashSet();
        foreach (var id in _speakerRows.Keys.Where(id => !visible.Contains(id)).ToArray())
        {
            _speakers.RemoveChild(_speakerRows[id].Row);
            _speakerRows.Remove(id);
        }

        foreach (var (id, speaker) in recent)
        {
            var packet = speaker.Packet;
            var identifiable = _voice.MayIdentifySpeaker(packet);
            var name = identifiable ? packet.Name : Loc.GetString("rucm-voice-unidentified");
            var route = packet.Route switch
            {
                VoiceRoute.Radio => packet.ChannelName,
                VoiceRoute.Hive => Loc.GetString("rucm-voice-hive"),
                _ => Loc.GetString("rucm-voice-local"),
            };
            if (_speakerRows.TryGetValue(id, out var existing))
            {
                existing.Name.Text = name;
                existing.Mute.UpdateMuted(_voice.IsMuted(id));
                existing.Route.Text = route;
                continue;
            }

            var mute = new VoiceMuteButton();
            mute.UpdateMuted(_voice.IsMuted(id));
            mute.OnPressed += _ =>
            {
                _voice.ToggleMute(id);
                mute.UpdateMuted(_voice.IsMuted(id));
            };
            var nameLabel = new Label { Text = name, HorizontalExpand = true, ClipText = true };
            var routeLabel = new Label { Text = route };
            var row = new BoxContainer
            {
                SeparationOverride = 6,
                Children = { nameLabel, routeLabel, mute },
            };
            _speakerRows.Add(id, (row, nameLabel, routeLabel, mute));
            _speakers.AddChild(row);
        }
    }

    private void RefreshRadio()
    {
        var latest = _voice.GetChannels();
        if (!_channels.SequenceEqual(latest))
        {
            _channels = latest;
            _channel.Clear();
            for (var i = 0; i < _channels.Count; i++)
                _channel.AddItem(_channels[i].Name, i);
        }

        var selected = _channels.FindIndex(c => c.Id == _voice.RadioChannel);
        if (selected >= 0)
            _channel.SelectId(selected);

        var hasRadio = _voice.Active && _voice.HasRadio;
        var powered = hasRadio && _voice.RadioPowered;
        _radioPower.Text = Loc.GetString(powered ? "rucm-voice-radio-power-off" : "rucm-voice-radio-power-on");
        _radioPower.Disabled = !hasRadio;
        _channel.Disabled = !powered || _channels.Count == 0;
        _previousChannel.Disabled = _nextChannel.Disabled = !powered || _channels.Count < 2;
        _radioDisplay.FontColorOverride = powered ? Color.FromHex("#A5E6D2") : Color.FromHex("#B1BAB7");
        _radioDisplay.Text = !powered || selected < 0
            ? Loc.GetString(!hasRadio ? "rucm-voice-radio-absent"
                : powered ? "rucm-voice-radio-no-presets" : "rucm-voice-radio-powered-off")
            : Loc.GetString("rucm-voice-radio-display", ("model", _voice.RadioModel), ("channel", selected + 1));
    }

    private void StepChannel(int direction)
    {
        if (_channels.Count < 2)
            return;

        var selected = _channels.FindIndex(c => c.Id == _voice.RadioChannel);
        var next = (Math.Max(0, selected) + direction + _channels.Count) % _channels.Count;
        _voice.SetRadioChannel(_channels[next].Id);
    }

    private void RefreshSpectrum()
    {
        var detected = _voice.RecordingSample ? null : _voice.SampleSpectrum;
        var eq = GetEdited().Eq;
        for (var band = 0; band < _bandReadings.Length; band++)
        {
            var gain = eq[band].ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture);
            _bandReadings[band].Text = detected == null
                ? Loc.GetString("rucm-voice-eq-gain", ("gain", gain))
                : Loc.GetString("rucm-voice-eq-reading", ("gain", gain),
                    ("level", detected[band].ToString("F0", CultureInfo.CurrentCulture)));
        }

        var hint = "rucm-voice-eq-no-sample";
        if (detected != null)
        {
            var strongest = detected.Max();
            hint = strongest < -50 ? "rucm-voice-eq-quiet"
                : detected[0] > detected[2] + 12 || detected[1] > detected[2] + 12 ? "rucm-voice-eq-heavy"
                : detected[4] > detected[3] + 3 ? "rucm-voice-eq-sharp"
                : "rucm-voice-eq-balanced";
        }

        _spectrumAdvice.Text = Loc.GetString(hint);
    }

    private void RefreshSampleControls()
    {
        _recordSample.Text = Loc.GetString(_voice.RecordingSample ? "rucm-voice-sample-record-stop" : "rucm-voice-sample-record");
        _playSample.Text = Loc.GetString(_voice.PlayingSample ? "rucm-voice-sample-play-stop" : "rucm-voice-sample-play");
        _recordSample.Disabled = !_voice.Available;
        _playSample.Disabled = !_voice.Available || _voice.RecordingSample || !_voice.HasSample;
        var seconds = _voice.SampleSeconds.ToString("F1", CultureInfo.CurrentCulture);
        if (_voice.RecordingSample)
        {
            _sampleStatus.Text = Loc.GetString("rucm-voice-sample-recording",
                ("seconds", seconds), ("limit", IVoiceInput.SampleLengthSeconds));
        }
        else
        {
            _sampleStatus.Text = _voice.HasSample
                ? Loc.GetString(_voice.PlayingSample ? "rucm-voice-sample-playing" : "rucm-voice-sample-ready", ("seconds", seconds))
                : Loc.GetString("rucm-voice-sample-empty", ("limit", IVoiceInput.SampleLengthSeconds));
        }
    }
}
