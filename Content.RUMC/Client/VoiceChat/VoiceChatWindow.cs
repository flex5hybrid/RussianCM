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
    private readonly Label _status = new();
    private readonly ProgressBar _rms = Meter(Color.FromHex("#82DABF"));
    private readonly ProgressBar _peak = Meter(Color.FromHex("#E7B369"));
    private readonly Label _levels = new();
    private readonly Label _clipping = new() { FontColorOverride = Color.FromHex("#FF7E73") };
    private readonly Label _diagnostics = new() { Visible = false };
    private readonly Label _advice = new();
    private readonly Dictionary<Slider, Label> _readouts = new();
    private float _clipHold;
    private readonly OptionButton _device = new();
    private readonly BoxContainer _speakers = new() { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 4 };
    private readonly Button _browser = new();
    private readonly Button _check = new();
    private readonly Button _preview = new();
    private readonly Button _previewRaw = new();
    private readonly Button _recordSample = new();
    private readonly Button _playSample = new();
    private readonly Label _sampleStatus = new();
    private readonly RichTextLabel _sampleSpectrum = new();
    private float[]? _displayedSpectrum;
    private readonly Button _activate = new();
    private readonly OptionButton _profiles = new();
    private readonly Button _reset = new();
    private readonly Label _eqNotice = new();
    private readonly Label _notice = new();
    private readonly Slider _pitch;
    private readonly Slider _formants;
    private readonly Slider _texture;
    private readonly Slider _gain;
    private readonly Slider[] _eqSliders = new Slider[VoiceEq.Count];
    private readonly Label[] _eqValues = new Label[VoiceEq.Count];
    private readonly VoiceEqGraph _eqGraph = new();
    private readonly Dictionary<Guid, (BoxContainer Row, Label Name, Label Route, VoiceMuteButton Mute)> _speakerRows = new();
    private readonly List<string> _deviceNames = new();
    private VoicePresetId _editing;
    private double _refresh;

    public VoiceChatWindow(VoiceChatSystem voice)
    {
        _voice = voice;
        _editing = voice.CharacterPreset;
        Title = Loc.GetString("rucm-voice-title");
        MinSize = new System.Numerics.Vector2(560, 480);

        var tabs = new TabContainer { VerticalExpand = true, HorizontalExpand = true };
        ContentsContainer.AddChild(tabs);
        var input = AddTab(tabs, "rucm-voice-tab-input");
        var changer = AddTab(tabs, "rucm-voice-tab-changer");
        var eq = AddTab(tabs, "rucm-eq-tab");
        _notice.Text = Loc.GetString("rucm-voice-transcription-notice");
        input.AddChild(_notice);
        Heading(input, "rucm-section-input");
        _status.ClipText = true;
        input.AddChild(_status);
        if (voice.BrowserMode)
        {
            _browser.OnPressed += _ => voice.ToggleBrowser();
            input.AddChild(_browser);
            _sampleStatus.Visible = false;
            input.AddChild(Row("rucm-voice-device", _device));
            _device.OnItemSelected += args => voice.UseBrowserTool(args.Id);
        }
        else
        {
            input.AddChild(Row("rucm-voice-device", _device));
            _device.OnItemSelected += SelectDevice;
            FillDevices();
            input.AddChild(Row("rucm-voice-meter-rms", _rms));
            input.AddChild(Row("rucm-voice-meter-peak", _peak));
            input.AddChild(new BoxContainer { SeparationOverride = 8, Children = { _levels, _clipping } });
            input.AddChild(_advice);
            input.AddChild(Toggle("rucm-details", false, show => _diagnostics.Visible = show));
            input.AddChild(_diagnostics);
        }

        _check.OnPressed += _ => voice.StartMicrophoneCheck();
        _preview.OnPressed += _ => voice.StartPreview(_editing, raw: false);
        _previewRaw.OnPressed += _ => voice.StartPreview(_editing, raw: true);
        input.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _check, _previewRaw },
        });

        var inputGain = AddSlider(input, "rucm-voice-input-gain", -18f, 12f, 0.5f, voice.SetInputGain);
        inputGain.SetValueWithoutEvent(voice.InputGain);
        input.AddChild(Toggle("rucm-voice-auto-gain", voice.AutomaticGain, voice.SetAutomaticGain));
        input.AddChild(Toggle("rucm-voice-noise-suppression", voice.NoiseSuppression, voice.SetNoiseSuppression));

        Heading(changer, "rucm-section-voice");
        _eqNotice.Text = Loc.GetString("rucm-voice-eq-disabled");
        eq.AddChild(_eqNotice);
        var presets = _profiles;
        foreach (var id in Enum.GetValues<VoicePresetId>())
            presets.AddItem(Loc.GetString($"rucm-voice-preset-{id.ToString().ToLowerInvariant()}"), (int) id);
        presets.SelectId((int) _editing);
        presets.OnItemSelected += args =>
        {
            presets.SelectId(args.Id);
            _editing = (VoicePresetId) args.Id;
            FillSliders();
            voice.SetPreviewPreset(_editing);
        };
        _activate.OnPressed += _ => voice.SelectPreset(_editing);
        _activate.Text = Loc.GetString("rucm-voice-use-preset");
        var reset = _reset;
        reset.Text = Loc.GetString("rucm-voice-reset-preset");
        reset.OnPressed += _ =>
        {
            voice.SetPreset(_editing, VoicePreset.Default(_editing));
            FillSliders();
            voice.SaveSettings();
        };
        changer.AddChild(Row("rucm-voice-preset", presets));
        changer.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _activate, reset },
        });
        _pitch = AddSlider(changer, "rucm-voice-pitch", -5f, 4f, 0.1f, value => UpdatePreset(GetEdited() with { Pitch = value }));
        _formants = AddSlider(changer, "rucm-voice-formants", -4f, 4f, 0.1f, value => UpdatePreset(GetEdited() with { Formants = value }));
        _texture = AddSlider(changer, "rucm-voice-texture", 0, 0.68f, 0.01f, value => UpdatePreset(GetEdited() with { Texture = value }));
        _gain = AddSlider(changer, "rucm-voice-gain", -12f, 4f, 0.5f, value => UpdatePreset(GetEdited() with { Gain = value }));
        _recordSample.OnPressed += _ =>
        {
            if (voice.BrowserMode)
                voice.UseBrowserTool(32);
            else
                voice.ToggleSampleRecording();
            RefreshSampleControls();
        };
        _playSample.OnPressed += _ =>
        {
            if (voice.BrowserMode)
                voice.UseBrowserTool(33);
            else
                voice.ToggleSamplePlayback(_editing);
            RefreshSampleControls();
        };
        _playSample.ToolTip = Loc.GetString("rucm-voice-sample-play-tooltip");
        changer.AddChild(new BoxContainer
        {
            SeparationOverride = 8,
            Children = { _preview, _recordSample, _playSample },
        });
        changer.AddChild(_sampleStatus);
        changer.AddChild(_sampleSpectrum);
        eq.AddChild(new Label { Text = Loc.GetString("rucm-voice-eq-response") });
        eq.AddChild(_eqGraph);
        for (var i = 0; i < VoiceEq.Count; i++)
        {
            var band = i;
            var frequency = VoiceEq.Frequencies[i];
            var slider = new Slider { MinValue = -VoiceEq.LimitDb, MaxValue = VoiceEq.LimitDb, HorizontalExpand = true };
            slider.ToolTip = Loc.GetString($"rucm-voice-eq-{frequency}");
            slider.OnValueChanged += _ =>
            {
                var gain = MathF.Round(slider.Value * 2f) / 2f;
                UpdatePreset(GetEdited() with { Eq = GetEdited().Eq.WithBand(band, gain) });
                RefreshEqualizer();
            };
            var readout = new Label { MinWidth = 74 };
            eq.AddChild(new BoxContainer
            {
                SeparationOverride = 8,
                Children =
                {
                    new Label { Text = Loc.GetString("rucm-voice-eq-frequency", ("frequency", frequency)), MinWidth = 75 },
                    slider,
                    readout,
                },
            });
            _eqSliders[i] = slider;
            _eqValues[i] = readout;
        }
        var guide = new RichTextLabel();
        guide.SetMessage(Loc.GetString("rucm-voice-eq-guide"));
        eq.AddChild(guide);
        FillSliders();

        Heading(input, "rucm-section-playback");
        input.AddChild(Toggle("rucm-sidetone", voice.Sidetone, voice.SetSidetone));
        var distance = new OptionButton();
        foreach (var level in Enum.GetValues<SpeechLevel>())
            distance.AddItem(Loc.GetString($"rucm-speech-{level.ToString().ToLowerInvariant()}"), (int) level);
        distance.SelectId((int) voice.Speech);
        distance.OnItemSelected += args =>
        {
            distance.SelectId(args.Id);
            voice.Speech = (SpeechLevel) args.Id;
        };
        input.AddChild(Row("rucm-speech", distance));

        var volume = AddSlider(input, "rucm-voice-volume", 0f, 1.5f, 0.01f, voice.SetVolume);
        volume.SetValueWithoutEvent(voice.Volume);

        input.AddChild(Toggle("rucm-show-hud", voice.HudPosition != VoiceHudPosition.Off,
            show => voice.SetHudPosition(show ? VoiceHudPosition.Right : VoiceHudPosition.Off)));
        input.AddChild(Toggle("rucm-voice-hud-compact", voice.CompactHud, voice.SetCompactHud));
        input.AddChild(new Label { Text = Loc.GetString("rucm-voice-help") });
        Heading(input, "rucm-voice-recent-speakers");
        input.AddChild(_speakers);
        OnClose += voice.SaveSettings;
        Refresh();
    }

    private static void Heading(BoxContainer parent, string key)
    {
        parent.AddChild(new PanelContainer
        {
            PanelOverride = new StyleBoxFlat(Color.FromHex("#1A3035"))
            {
                BorderColor = Color.FromHex("#68C7B5"),
                BorderThickness = new Thickness(3, 0, 0, 0),
            },
            Children = { new Label { Text = Loc.GetString(key), Margin = new Thickness(10, 5),
                FontColorOverride = Color.FromHex("#A4E8DE") } },
        });
    }

    private static BoxContainer AddTab(TabContainer tabs, string title)
    {
        var content = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 8,
            Margin = new Thickness(10),
        };
        var scroll = new ScrollContainer { HScrollEnabled = false, Children = { content } };
        tabs.AddChild(scroll);
        TabContainer.SetTabTitle(scroll, Loc.GetString(title));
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
        RefreshEqualizer();
    }

    private void RefreshEqualizer()
    {
        var eq = GetEdited().Eq;
        _eqGraph.SetBands(eq);
        for (var i = 0; i < VoiceEq.Count; i++)
        {
            _eqSliders[i].SetValueWithoutEvent(eq[i]);
            _eqValues[i].Text = Loc.GetString("rucm-voice-eq-gain",
                ("gain", eq[i].ToString("+0.0;-0.0;0.0", CultureInfo.CurrentCulture)));
        }
    }

    private CheckBox Toggle(string label, bool value, Action<bool> onChanged)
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

    private Slider AddSlider(BoxContainer parent, string label, float min, float max, float step, Action<float> onChanged)
    {
        var slider = new Slider { MinValue = min, MaxValue = max, MinWidth = 240, HorizontalExpand = true };
        slider.OnValueChanged += _ => onChanged(Math.Clamp(MathF.Round(slider.Value / step) * step, min, max));
        var readout = new Label { MinWidth = 58 };
        _readouts.Add(slider, readout);
        parent.AddChild(Row(label, new BoxContainer
        {
            HorizontalExpand = true,
            SeparationOverride = 8,
            Children = { slider, readout },
        }));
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
        if (_voice.BrowserMode)
        {
            if (_deviceNames.Count != _voice.DeviceCount + 1)
            {
                _device.Clear();
                _deviceNames.Clear();
                for (var i = 0; i <= _voice.DeviceCount; i++)
                {
                    var name = i == 0 ? Loc.GetString("rucm-voice-device-default")
                        : Loc.GetString("rucm-voice-device") + " " + i;
                    _deviceNames.Add(name);
                    _device.AddItem(name, i);
                }
            }
            _device.TrySelectId(_voice.BrowserDevice);
            _device.Disabled = !_voice.BrowserMic || _voice.Checking || _voice.Previewing
                || _voice.Transmitting != null || _voice.BrowserRecording || _voice.BrowserPlaying;
        }
        _browser.Disabled = !_voice.Active || !_voice.BrowserConfigured;
        _browser.Text = Loc.GetString(_voice.BrowserReady ? "rucm-browser-disconnect" : "rucm-browser-connect");
        _browser.ToolTip = _voice.BrowserOrigin;
        _status.Text = Loc.GetString(!_voice.Active ? "rucm-voice-off"
            : _voice.BrowserMode && !_voice.BrowserConfigured ? "rucm-voice-client-required"
            : _voice.BrowserMode && !_voice.BrowserReady ? "rucm-browser-help"
            : _voice.BrowserReady && !_voice.BrowserMic ? "rucm-browser-listening"
            : _voice.Status);
        foreach (var (slider, label) in _readouts)
            label.Text = slider.Value.ToString("0.##", CultureInfo.CurrentCulture);
        var stats = _voice.Diagnostics;
        var culture = CultureInfo.CurrentCulture;
        _advice.Visible = _voice.Available;
        _advice.Text = Loc.GetString(_clipHold > 0 ? "rucm-input-loud"
            : stats.Input.RmsDbfs < -48 ? "rucm-input-quiet" : "rucm-input-ok");
        _advice.FontColorOverride = Color.FromHex(_clipHold > 0 ? "#FF907C" : "#A4E8DE");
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
        _preview.Disabled = _previewRaw.Disabled = !_voice.Available;
        _notice.Visible = _voice.Transcribing;
        _eqNotice.Visible = !_voice.EqualizerEnabled;
        foreach (var slider in _eqSliders)
            slider.Disabled = !_voice.EqualizerEnabled;
        _activate.Disabled = _editing == _voice.HumanPreset || _editing is VoicePresetId.Yautja or VoicePresetId.Xeno;
        RefreshSampleControls();

        var recent = _voice.Speakers.OrderByDescending(pair => _voice.IsMuted(pair.Key))
            .ThenByDescending(pair => pair.Value.LastHeard).Take(24).ToArray();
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
                VoiceRoute.Ooc => "OOC",
                VoiceRoute.Hive => Loc.GetString("rucm-voice-hive"),
                _ => Loc.GetString("rucm-voice-local"),
            };
            if (_speakerRows.TryGetValue(id, out var existing))
            {
                existing.Name.Text = speaker.Name;
                existing.Route.Text = route;
                existing.Mute.SetMuted(_voice.IsMuted(id));
                continue;
            }

            var mute = new VoiceMuteButton();
            mute.SetMuted(_voice.IsMuted(id));
            mute.OnPressed += _ =>
            {
                _voice.ToggleMute(id);
                mute.SetMuted(_voice.IsMuted(id));
            };
            var nameLabel = new Label { Text = speaker.Name, HorizontalExpand = true, ClipText = true };
            var volume = new Slider { MinWidth = 112, MinValue = 0, MaxValue = 2 };
            var percent = new Label { MinWidth = 48 };
            volume.SetValueWithoutEvent(_voice.SpeakerVolume(id));
            percent.Text = $"{volume.Value * 100:0}%";
            volume.OnValueChanged += _ =>
            {
                var gain = MathF.Round(volume.Value * 100) / 100;
                _voice.SetSpeakerVolume(id, gain);
                percent.Text = $"{gain * 100:0}%";
            };
            var routeLabel = new Label { Text = route };
            var row = new BoxContainer
            {
                SeparationOverride = 6,
                Children = { nameLabel, routeLabel, volume, percent, mute },
            };
            _speakerRows.Add(id, (row, nameLabel, routeLabel, mute));
            _speakers.AddChild(row);
        }
    }

    private void RefreshSampleControls()
    {
        if (_voice.BrowserMode)
        {
            var busy = !_voice.BrowserMic || !_voice.CanRecord || _voice.Checking || _voice.Previewing
                || _voice.Transmitting != null;
            _recordSample.Text = Loc.GetString(_voice.BrowserRecording ? "rucm-voice-sample-record-stop" : "rucm-voice-sample-record");
            _playSample.Text = Loc.GetString(_voice.BrowserPlaying ? "rucm-voice-sample-play-stop" : "rucm-voice-sample-play");
            _recordSample.Disabled = busy || _voice.BrowserPlaying;
            _playSample.Disabled = busy || _voice.BrowserRecording || !_voice.BrowserSample;
            return;
        }
        if (_displayedSpectrum != _voice.SampleSpectrum)
        {
            _displayedSpectrum = _voice.SampleSpectrum;
            var levels = new List<string>();
            for (var i = 0; i < _displayedSpectrum.Length; i++)
                levels.Add($"{VoiceEq.Frequencies[i]}: {_displayedSpectrum[i]:F0}");
            _sampleSpectrum.Visible = levels.Count > 0;
            _sampleSpectrum.SetMessage(Loc.GetString("rucm-voice-sample-spectrum", ("levels", string.Join("  ·  ", levels))));
        }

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
