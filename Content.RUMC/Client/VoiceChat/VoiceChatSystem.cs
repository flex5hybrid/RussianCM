using System.Globalization;
using System.Linq;
using System.Threading;
using Content.Client.Examine;
using Content.Shared._RMC14.Armor.ThermalCloak;
using Content.Shared._RMC14.Stealth;
using Content.Shared._RMC14.Xenonids;
using Content.Shared._RMC14.Xenonids.Invisibility;
using Content.Shared._RuCM.VoiceChat;
using Content.Shared.CMU14.Input;
using Content.Shared.CMU14.Yautja;
using Content.Shared.Ghost.Components;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Input;
using Robust.Shared.Input.Binding;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._RuCM.VoiceChat;

public sealed partial class VoiceChatSystem : EntitySystem
{
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IPrototypeManager _protos = default!;
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IEyeManager _eye = default!;
    [Dependency] private IOverlayManager _overlays = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private ExamineSystem _examine = default!;
    [Dependency] private TagSystem _tags = default!;
    [Dependency] private IInputManager _keys = default!;
    [Dependency] private PortableRadioSystem _portableRadios = default!;
    private static readonly ProtoId<TagPrototype> HideContextMenu = "HideContextMenu";

    private readonly Dictionary<Guid, VoicePlaybackStream> _streams = new();
    private readonly Dictionary<Guid, Speaker> _speakers = new();
    private readonly List<Guid> _expired = new();
    private readonly Dictionary<VoicePresetId, VoicePreset> _presets = new();
    private static readonly HashSet<Guid> Muted = new();
    private sealed record ProcessingParameters(VoicePresetId Profile, VoicePreset Preset, VoiceInputSettings Input);
    private ProcessingParameters? _previewParameters;
    private IVoiceInput? _input;
    private VoiceInputDiagnostics _lastInputDiagnostics;
    private long _closedOverflows;
    private long _closedDrops;
    private double _peakProcessing;
    private TimeSpan _retryInputAt;
    private bool _shuttingDown;
    private IVoicePlayback? _monitor;
    private IVoicePlayback? _cue;
    private IVoiceDecoder? _sidetoneDecoder;
    private readonly short[] _sidetoneFrame = new short[VoiceFormat.FrameSamples];
    private EntityUid? _observedRadio;
    private string _observedChannel = "";
    internal bool Sidetone => _cfg.GetCVar(VoiceChatConfig.Sidetone);
    internal void SetSidetone(bool enabled)
    {
        _cfg.SetCVar(VoiceChatConfig.Sidetone, enabled);
        if (!enabled && Transmitting != null)
        {
            _monitor?.Dispose();
            _monitor = null;
            _sidetoneDecoder?.Dispose();
            _sidetoneDecoder = null;
        }
    }
    internal SpeechLevel Speech { get; set; }
    internal bool EqualizerEnabled => _cfg.GetCVar(VoiceChatConfig.EqualizerEnabled);
    internal bool Transcribing => _cfg.GetCVar(VoiceChatConfig.Transcribe);
    private readonly Dictionary<Guid, float> _volumes = new();
    internal float SpeakerVolume(Guid id) => _volumes.GetValueOrDefault(id, 1f);

    internal void SetSpeakerVolume(Guid id, float gain)
    {
        if (!float.IsFinite(gain))
            return;
        if (gain == 1f)
            _volumes.Remove(id);
        else
            _volumes[id] = Math.Clamp(gain, 0f, 2f);
    }
    internal bool OocEnabled => Active && _cfg.GetCVar(VoiceChatConfig.Ooc)
        && _cfg.GetCVar(Content.Shared.CCVar.CCVars.OocEnabled);
    private bool CanSendOoc => OocEnabled && !_shuttingDown && _clyde.IsFocused && Available;

    internal void HoldOoc(bool down)
    {
        if (!down)
        {
            if (Transmitting == VoiceRoute.Ooc)
                EndCapture();
            return;
        }
        if (!CanSendOoc || Checking || LocalAudioActive || Transmitting != null)
            return;
        _radioHeld = _localHeld = false;
        // Do not carry the local microphone pre-roll into a server-wide broadcast.
        CloseInput();
        BeginCapture(VoiceInputMode.Transmit, VoiceRoute.Ooc, VoicePresetId.Natural);
        Cue(650, 860, 0.045f);
    }
    internal bool Linked => _players.LocalEntity is { } user && _portableRadios.TryHeadphones(user, out var ears)
        && ears.Comp.Linked;

    private void RadioCue(bool keyDown)
    {
        _cue?.Dispose();
        _cue = VoiceAudioBackend.Current?.OpenPlayback();
        if (_cue == null)
            return;
        _cue.Queue(RadioSound.Key(keyDown));
        _cue.Play(0, Volume * 0.55f);
    }

    private void Cue(float start, float end, float duration)
    {
        _cue?.Dispose();
        _cue = VoiceAudioBackend.Current?.OpenPlayback();
        if (_cue == null)
            return;
        var samples = new short[(int) (VoiceFormat.SampleRate * duration)];
        var phase = 0f;
        for (var i = 0; i < samples.Length; i++)
        {
            var t = (float) i / samples.Length;
            phase += MathF.Tau * (start + (end - start) * t) / VoiceFormat.SampleRate;
            var envelope = MathF.Min(1, t * 24) * (1 - t);
            samples[i] = (short) (5600 * envelope * (MathF.Sin(phase) + 0.18f * MathF.Sin(2 * phase)));
        }
        _cue.Queue(samples);
        _cue.Play(0, Volume * 0.55f);
    }
    private short[] _voiceSample = [];
    internal float[] SampleSpectrum { get; private set; } = [];
    private VoiceSamplePlayback? _samplePlayback;
    private TimeSpan _checkUntil;
    private VoiceRoute? _captureRoute;
    private VoiceInputMode _inputMode;
    private bool _localHeld;
    private bool _radioHeld;
    private ushort _stream;
    private int _checkFramesSent;
    private string _transmitChannel = "";
    private VoiceChatWindow? _window;
    private VoiceChatOverlay? _overlay;

    internal readonly record struct Speaker(string Name, VoiceRoute Route, string Channel, TimeSpan LastHeard, MsgVoicePlayback Packet);
    internal IReadOnlyDictionary<Guid, Speaker> Speakers => _speakers;
    internal bool Active => _cfg.GetCVar(VoiceChatConfig.Enabled) && _net.IsConnected;
    internal bool Available => !BrowserMode || BrowserMic;
    internal bool Verified { get; private set; }

    internal VoiceInputDiagnostics Diagnostics
    {
        get
        {
            var current = _input?.Diagnostics ?? _lastInputDiagnostics;
            return current with
            {
                Overflows = _closedOverflows + (_input == null ? 0 : current.Overflows),
                DroppedFrames = _closedDrops + (_input == null ? 0 : current.DroppedFrames),
                PeakProcessingMilliseconds = Math.Max(_peakProcessing, current.PeakProcessingMilliseconds),
            };
        }
    }
    internal float InputGain => Math.Clamp(FiniteGain(_cfg.GetCVar(VoiceChatConfig.InputGain)), -18f, 12f);
    internal bool AutomaticGain => _cfg.GetCVar(VoiceChatConfig.AutomaticGain);
    internal bool NoiseSuppression => _cfg.GetCVar(VoiceChatConfig.NoiseSuppression);
    internal bool CompactHud => _cfg.GetCVar(VoiceChatConfig.CompactHud);
    internal VoiceHudPosition HudPosition => Enum.TryParse<VoiceHudPosition>(_cfg.GetCVar(VoiceChatConfig.HudPosition), out var position)
        && Enum.IsDefined(position) ? position : VoiceHudPosition.Right;

    internal bool Checking => _captureRoute == VoiceRoute.MicrophoneCheck;
    internal bool Previewing => _inputMode is VoiceInputMode.MonitorRaw or VoiceInputMode.MonitorProcessed;
    internal bool PreviewRaw => _inputMode == VoiceInputMode.MonitorRaw;
    internal bool RecordingSample => _inputMode == VoiceInputMode.RecordSample;
    internal bool PlayingSample => _samplePlayback != null;
    internal bool HasSample => _voiceSample.Length != 0;
    internal double SampleSeconds => (double) (RecordingSample ? Diagnostics.RecordedSamples : _voiceSample.Length)
        / VoiceFormat.SampleRate;
    private bool LocalAudioActive => Previewing || RecordingSample || PlayingSample || BrowserRecording || BrowserPlaying;
    internal string Status { get; private set; } = "rucm-voice-status-idle";
    internal VoiceRoute? Transmitting => _captureRoute is VoiceRoute.Local or VoiceRoute.Radio or VoiceRoute.Hive or VoiceRoute.Ooc
        ? _captureRoute
        : null;

    private string _legacyChannel = "";
    [Dependency] private Content.Shared.CMU14.Radio.CMUVoiceRadioSystem _handhelds = default!;
    private bool HasHandheld => _players.LocalEntity is { } user && _handhelds.TryGetRadio(user, out _);
    internal EntityUid? ActiveRadio
    {
        get
        {
            if (_players.LocalEntity is not { } body)
                return null;
            if (_portableRadios.TryGetActiveRadio(body, out var radio))
                return radio;
            return !HasHandheld && _portableRadios.TryJoeChannel(body, "", out _) ? body : null;
        }
    }

    internal string Frequency => TunedChannel is { Length: > 0 } id && _protos.TryIndex<RadioChannelPrototype>(id, out var channel)
        ? channel.Frequency.FormatMegahertz() + " MHz" : "—";

    internal string TunedChannel
    {
        get
        {
            if (_players.LocalEntity is { } user && _handhelds.TryGetRadio(user, out var handheld)
                && _handhelds.TryGetChannel(handheld, out var preset))
                return preset.ID;
            if (ActiveRadio is not { } radio)
                return "";
            if (TryComp(radio, out EncryptionKeyHolderComponent? keys))
                return _portableRadios.GetChannel(radio, keys);
            return _portableRadios.TryJoeChannel(radio, _legacyChannel, out var intrinsic) ? intrinsic.ID : "";
        }
    }

    internal string RadioChannel => CompOrNull<PortableRadioComponent>(ActiveRadio)?.Channel ?? _legacyChannel;
    internal string Device => _cfg.GetCVar(VoiceChatConfig.Device);
    internal float Volume
    {
        get
        {
            var volume = _cfg.GetCVar(VoiceChatConfig.Volume);
            return float.IsFinite(volume) ? Math.Clamp(volume, 0f, 1.5f) : 0.85f;
        }
    }
    internal VoicePresetId HumanPreset { get; private set; }
    internal VoicePresetId CharacterPreset => _players.LocalEntity is { } entity
        ? HasComp<XenoComponent>(entity) ? VoicePresetId.Xeno
            : HasComp<YautjaComponent>(entity) ? VoicePresetId.Yautja : HumanPreset
        : HumanPreset;

    public override void Initialize()
    {
        SubscribeNetworkEvent<BrowserVoiceState>(OnBrowserState);
        _clyde.OnWindowFocused += OnFocused;
        SubscribeLocalEvent<LocalPlayerDetachedEvent>(OnDetached);
        SubscribeLocalEvent<GetVerbsEvent<ExamineVerb>>(AddMuteVerb);
        ReadPreferences();
        CommandBinds.Builder
            .Bind(CMUKeyFunctions.CMUTalkLocal, InputCmdHandler.FromDelegate(_ => Hold(false, true), _ => Hold(false, false)))
            .Bind(CMUKeyFunctions.CMUTalkRadio, InputCmdHandler.FromDelegate(_ => Hold(true, true), _ => Hold(true, false)))
            .Bind(CMUKeyFunctions.CMUVoiceChat, InputCmdHandler.FromDelegate(_ => OpenSettings()))
            .Register<VoiceChatSystem>();
        _overlay = new VoiceChatOverlay(this, _transform, _eye);
        _overlays.AddOverlay(_overlay);
    }

    public override void Shutdown()
    {
        _clyde.OnWindowFocused -= OnFocused;
        CommandBinds.Unregister<VoiceChatSystem>();
        if (_overlay != null)
            _overlays.RemoveOverlay(_overlay);
        _shuttingDown = true;
        ResetConnection();
        base.Shutdown();
    }

    private void ResetConnection()
    {
        BrowserReady = BrowserMic = false;
        _tools = 0;
        _requestedUntil = TimeSpan.Zero;
        _localHeld = _radioHeld = false;
        EndCapture(closeDevice: true);
        foreach (var stream in _streams.Values)
            stream.Dispose();
        _streams.Clear();
        _cue?.Dispose();
        _cue = null;
        _speakers.Clear();
        _volumes.Clear();
        Verified = false;
        _legacyChannel = "";
        Status = "rucm-voice-status-idle";
        _window?.Close();
    }

    private void OnFocused(WindowFocusedEventArgs ev)
    {
        if (!ev.Focused)
            StopAllInput();
    }

    private void OnDetached(LocalPlayerDetachedEvent ev)
    {
        StopAllInput();
        _legacyChannel = "";
    }

    private void StopAllInput()
    {
        _localHeld = _radioHeld = false;
        EndCapture(closeDevice: true);
    }

    public void OpenSettings()
    {
        if (_window is { IsOpen: true })
        {
            _window.MoveToFront();
            return;
        }

        _window = new VoiceChatWindow(this);
        _window.OnClose += () =>
        {
            if (Checking || LocalAudioActive)
                EndCapture();
            _window = null;
        };
        _window.OpenCentered();
    }

    internal IReadOnlyList<string> GetDevices() => VoiceAudioBackend.Current?.GetCaptureDevices() ?? [];

    internal List<(string Id, string Name)> GetChannels()
    {
        var result = new List<(string, string)> { ("", Loc.GetString("rucm-voice-radio-default")) };
        if (ActiveRadio is { } joe && joe == _players.LocalEntity && TryComp(joe, out IntrinsicRadioTransmitterComponent? tx))
        {
            foreach (var id in tx.Channels.OrderBy(id => id.Id, StringComparer.Ordinal))
            {
                if (_protos.TryIndex(id, out RadioChannelPrototype? assigned))
                    result.Add((id.Id, assigned.LocalizedName));
            }
            return result;
        }
        if (ActiveRadio is not { } radio || !TryComp(radio, out EncryptionKeyHolderComponent? keys))
        {
            return result;
        }

        var portable = HasComp<PortableRadioComponent>(radio);
        foreach (var id in keys.Channels.OrderBy(id => id.Id, StringComparer.Ordinal))
        {
            if ((portable || !keys.ReadOnlyChannels.Contains(id)) && _protos.TryIndex(id, out RadioChannelPrototype? channel))
                result.Add((id.Id, _portableRadios.ChannelLabel(keys, channel)));
        }

        return result;
    }

    internal void SelectRadioChannel(string channel)
    {
        if (!_net.IsConnected || ActiveRadio is not { } radio)
            return;

        if (HasComp<PortableRadioComponent>(radio))
            RaiseNetworkEvent(new SelectPortableRadioChannelEvent(channel));
        else
            _legacyChannel = channel;
    }

    internal void SetDevice(string device)
    {
        StopAllInput();
        _retryInputAt = TimeSpan.Zero;
        _cfg.SetCVar(VoiceChatConfig.Device, device);
        _cfg.SaveToFile();
    }

    private static float FiniteGain(float value) => float.IsFinite(value) ? value : 6f;

    internal void SetInputGain(float value)
    {
        _cfg.SetCVar(VoiceChatConfig.InputGain, value);
        RefreshPreview();
    }

    internal void SetAutomaticGain(bool value)
    {
        _cfg.SetCVar(VoiceChatConfig.AutomaticGain, value);
        RefreshPreview();
    }

    internal void SetNoiseSuppression(bool value)
    {
        _cfg.SetCVar(VoiceChatConfig.NoiseSuppression, value);
        RefreshPreview();
    }
    internal void SetCompactHud(bool value) => _cfg.SetCVar(VoiceChatConfig.CompactHud, value);
    internal void SetHudPosition(VoiceHudPosition value) => _cfg.SetCVar(VoiceChatConfig.HudPosition, value.ToString());

    internal void SetVolume(float volume) => _cfg.SetCVar(VoiceChatConfig.Volume, volume);
    internal void SaveSettings() => _cfg.SaveToFile();

    internal VoicePreset GetPreset(VoicePresetId id) => _presets.GetValueOrDefault(id, VoicePreset.Default(id));

    internal void SelectPreset(VoicePresetId id)
    {
        if (id is VoicePresetId.Yautja or VoicePresetId.Xeno)
            return;
        HumanPreset = id;
        SavePresets();
    }

    internal void SetPreset(VoicePresetId id, VoicePreset preset)
    {
        _presets[id] = preset.Clamp();
        WritePresets();
        RefreshPreview();
    }

    private void ReadPreferences()
    {
        var values = _cfg.GetCVar(VoiceChatConfig.Presets).Split(';');
        if (Enum.TryParse<VoicePresetId>(values[0], out var active) && Enum.IsDefined(active)
            && active is not (VoicePresetId.Yautja or VoicePresetId.Xeno))
        {
            HumanPreset = active;
        }

        foreach (var value in values.AsSpan(1))
        {
            var pair = value.Split(':');
            if (pair.Length != 5 && pair.Length != 5 + VoiceEq.Count
                || !Enum.TryParse<VoicePresetId>(pair[0], out var id) || !Enum.IsDefined(id)
                || !Parse(pair[1], out var pitch) || !Parse(pair[2], out var formants)
                || !Parse(pair[3], out var texture) || !Parse(pair[4], out var gain))
            {
                continue;
            }
            var eq = default(VoiceEq);
            for (var i = 0; i < VoiceEq.Count && pair.Length > 5; i++)
                if (Parse(pair[5 + i], out var band))
                    eq = eq.WithBand(i, band);
            _presets[id] = new VoicePreset(pitch, formants, texture, gain, eq).Clamp();
        }

        static bool Parse(string value, out float result) =>
            float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);
    }

    private void WritePresets()
    {
        var culture = CultureInfo.InvariantCulture;
        // An explicit array selects the array overload supported by the content verifier.
        var entries = _presets.Select(pair => string.Join(':', new[]
        {
            pair.Key.ToString(),
            pair.Value.Pitch.ToString(culture),
            pair.Value.Formants.ToString(culture),
            pair.Value.Texture.ToString(culture),
            pair.Value.Gain.ToString(culture),
            pair.Value.Eq.Bass.ToString(culture),
            pair.Value.Eq.Body.ToString(culture),
            pair.Value.Eq.LowMid.ToString(culture),
            pair.Value.Eq.Mid.ToString(culture),
            pair.Value.Eq.Presence.ToString(culture),
            pair.Value.Eq.Air.ToString(culture),
        }));
        _cfg.SetCVar(VoiceChatConfig.Presets, $"{HumanPreset};{string.Join(';', entries)}");
    }

    private void SavePresets()
    {
        WritePresets();
        _cfg.SaveToFile();
    }

    internal bool IsMuted(Guid speaker) => Muted.Contains(speaker);

    internal void ToggleMute(Guid speaker)
    {
        if (!Muted.Remove(speaker))
        {
            Muted.Add(speaker);
            if (_streams.Remove(speaker, out var stream))
                stream.Dispose();
        }
    }

    private void AddMuteVerb(GetVerbsEvent<ExamineVerb> args)
    {
        if (!Active || args.User != _players.LocalEntity || args.Target == args.User
            || !_examine.CanExamine(args.User, args.Target)
            || !_players.TryGetSessionByEntity(args.Target, out var session))
        {
            return;
        }

        var speaker = session.UserId.UserId;
        args.Verbs.Add(new ExamineVerb
        {
            Text = Loc.GetString(IsMuted(speaker) ? "rucm-voice-unmute" : "rucm-voice-mute"),
            ClientExclusive = true,
            ShowOnExamineTooltip = false,
            Act = () => ToggleMute(speaker),
        });
    }

    private bool CanTransmit => Available && Active && !_shuttingDown && _clyde.IsFocused && _ui.KeyboardFocused == null
        && _players.LocalEntity is { } body && !HasComp<GhostComponent>(body);

    private void Hold(bool radio, bool held)
    {
        if (Transmitting == VoiceRoute.Ooc)
            return;
        if (held && (!CanTransmit || Checking || LocalAudioActive))
            return;
        if (radio)
            _radioHeld = held || IsPttDown(CMUKeyFunctions.CMUTalkRadio);
        else
            _localHeld = held || IsPttDown(CMUKeyFunctions.CMUTalkLocal);

        if (!CanTransmit || Checking || LocalAudioActive)
            return;

        VoiceRoute? route = _radioHeld ? IsXeno() ? VoiceRoute.Hive : VoiceRoute.Radio
            : _localHeld ? VoiceRoute.Local : null;

        if (route == null)
        {
            if (Transmitting != null)
                EndCapture();
            return;
        }

        if (route == VoiceRoute.Radio && ActiveRadio == null && !HasHandheld)
        {
            EndCapture();
            Status = "rucm-voice-no-radio";
            Cue(255, 125, 0.09f);
            return;
        }
        if (Transmitting != route)
        {
            BeginCapture(VoiceInputMode.Transmit, route, CharacterPreset);
            if (route == VoiceRoute.Radio)
                RadioCue(true);
            else
                Cue(420, 680, 0.046f);
        }
    }

    private bool IsPttDown(BoundKeyFunction key)
    {
        foreach (var binding in _keys.GetKeyBindings(key))
        {
            if (binding.State == BoundKeyState.Down && _keys.IsKeyDown(binding.BaseKey))
                return true;
        }
        return false;
    }

    private bool IsXeno() => _players.LocalEntity is { } entity && HasComp<XenoComponent>(entity);

    internal void StartMicrophoneCheck()
    {
        if (Checking)
        {
            EndCapture();
            return;
        }

        if (Active)
            BeginCapture(VoiceInputMode.Check, VoiceRoute.MicrophoneCheck, VoicePresetId.Natural);
    }

    internal void StartPreview(VoicePresetId preset, bool raw)
    {
        var mode = raw ? VoiceInputMode.MonitorRaw : VoiceInputMode.MonitorProcessed;
        if (_inputMode == mode)
            EndCapture();
        else
            BeginCapture(mode, null, preset);
    }

    internal void ToggleSampleRecording()
    {
        if (RecordingSample)
            EndCapture();
        else
            BeginCapture(VoiceInputMode.RecordSample, null, VoicePresetId.Natural);
    }

    internal void ToggleSamplePlayback(VoicePresetId preset)
    {
        if (PlayingSample)
        {
            EndCapture();
            return;
        }

        if (!HasSample || RecordingSample || _shuttingDown || !_clyde.IsFocused
            || VoiceAudioBackend.Current is not { } backend)
        {
            return;
        }

        StopAllInput();
        if (backend.OpenPlayback() is not { } playback)
        {
            Status = "rucm-voice-no-playback";
            return;
        }

        Status = "rucm-voice-status-idle";
        _samplePlayback = new VoiceSamplePlayback(playback, _voiceSample, CreateProcessor(preset));
    }

    private void BeginCapture(VoiceInputMode mode, VoiceRoute? route, VoicePresetId preset)
    {
        if (!Available || _shuttingDown || !_clyde.IsFocused)
            return;

        if (LocalAudioActive || Transmitting != null && mode != VoiceInputMode.Transmit)
            EndCapture();
        if (_input?.Diagnostics.Failed == true)
            CloseInput();

        _browserPreset = preset;
        _captureRoute = route;
        _inputMode = mode;
        _stream = unchecked((ushort) (_stream + 1));
        _checkFramesSent = 0;
        _transmitChannel = TunedChannel;
        if (mode != VoiceInputMode.Transmit)
            _localHeld = _radioHeld = false;
        if (mode == VoiceInputMode.Check)
            _checkUntil = _timing.RealTime + TimeSpan.FromSeconds(7);

        if (BrowserReady)
        {
            Status = Checking ? "rucm-voice-mic-calibration" : Previewing ? "rucm-voice-preview-active" : "rucm-voice-status-idle";
            UpdateBrowser(true);
            return;
        }
        _input ??= VoiceAudioBackend.Current!.OpenInput(Device);
        _input.SetMode(mode, mode switch
        {
            VoiceInputMode.Transmit => CreateProcessor(preset, live: true),
            VoiceInputMode.MonitorProcessed => CreateProcessor(preset, live: true),
            _ => null,
        });
        Status = mode switch
        {
            VoiceInputMode.Check => "rucm-voice-mic-calibration",
            VoiceInputMode.MonitorRaw or VoiceInputMode.MonitorProcessed => "rucm-voice-preview-active",
            _ => "rucm-voice-status-idle",
        };
    }

    private VoicePreset EffectivePreset(VoicePresetId id)
    {
        var p = GetPreset(id).Clamp();
        return EqualizerEnabled ? p : p with { Eq = default };
    }

    private ProcessingParameters GetProcessingParameters(VoicePresetId preset) =>
        new(preset, EffectivePreset(preset), new VoiceInputSettings(InputGain, AutomaticGain, NoiseSuppression));

    internal void SetPreviewPreset(VoicePresetId preset)
    {
        if (Previewing)
            _browserPreset = preset;
        if (_inputMode == VoiceInputMode.MonitorProcessed)
            Interlocked.Exchange(ref _previewParameters, GetProcessingParameters(preset));
    }

    private void RefreshPreview()
    {
        if (_previewParameters is { } parameters)
            Interlocked.Exchange(ref _previewParameters, GetProcessingParameters(parameters.Profile));
    }

    private VoiceInputProcessor CreateProcessor(VoicePresetId preset, bool live = false)
    {
        // Background processing sees snapshots and owns the stateful DSP instance.
        var processor = new VoiceProcessor();
        var snapshot = GetProcessingParameters(preset);
        if (live)
            Interlocked.Exchange(ref _previewParameters, snapshot);
        return (pcm, level) =>
        {
            var parameters = live ? Interlocked.CompareExchange(ref _previewParameters, null, null) ?? snapshot : snapshot;
            processor.Process(pcm, parameters.Preset, parameters.Profile, parameters.Input, level);
        };
    }

    private void CloseInput()
    {
        if (_input == null)
            return;

        _input.SetMode(VoiceInputMode.Idle);
        var stats = _input.Diagnostics;
        _closedOverflows += stats.Overflows;
        _closedDrops += stats.DroppedFrames;
        _peakProcessing = Math.Max(_peakProcessing, stats.PeakProcessingMilliseconds);
        _lastInputDiagnostics = stats with { Ready = false, Input = default, Output = default, BufferedFrames = 0, QueueMilliseconds = 0 };
        _input.Dispose();
        _input = null;
    }

    private void EndCapture(bool closeDevice = false)
    {
        if (RecordingSample && _input?.StopRecording() is { Length: > 0 } recording)
        {
            _voiceSample = recording;
            SampleSpectrum = VoiceSampleSpectrum.Analyze(recording);
        }
        if (Previewing && Status == "rucm-voice-preview-active")
            Status = "rucm-voice-status-idle";
        if (Transmitting != null && !closeDevice && _clyde.IsFocused)
        {
            if (Transmitting == VoiceRoute.Radio)
                RadioCue(false);
            else
                Cue(540, 265, 0.04f);
        }
        _sidetoneDecoder?.Dispose();
        _sidetoneDecoder = null;
        var stopping = _inputMode != VoiceInputMode.Idle;
        _captureRoute = null;
        _inputMode = VoiceInputMode.Idle;
        if (stopping)
            UpdateBrowser(true);
        Interlocked.Exchange(ref _previewParameters, null);
        if (closeDevice)
            CloseInput();
        else
            _input?.SetMode(VoiceInputMode.Idle);
        _monitor?.Dispose();
        _monitor = null;
        _samplePlayback?.Dispose();
        _samplePlayback = null;
    }

    internal void OnStatus(MsgVoiceStatus msg)
    {
        switch (msg.Status)
        {
            case VoiceStatus.Verified:
                Verified = true;
                if (Checking)
                    EndCapture();
                Status = "rucm-voice-mic-ok";
                break;
            case VoiceStatus.Unverified:
                Verified = false;
                Status = "rucm-voice-mic-required";
                OpenSettings();
                break;
            case VoiceStatus.NoRadio:
            case VoiceStatus.RadioUnavailable:
                Status = msg.Status == VoiceStatus.NoRadio ? "rucm-voice-no-radio" : "rucm-voice-radio-unavailable";
                break;
        }
    }

    internal void OnPlayback(MsgVoicePlayback msg)
    {
        if (!Active || BrowserMode && !BrowserReady
            || msg.Route == VoiceRoute.Ooc && !OocEnabled
            || msg.Route is not (VoiceRoute.Local or VoiceRoute.Radio or VoiceRoute.Hive or VoiceRoute.Ooc))
        {
            return;
        }

        var now = _timing.RealTime;
        var name = msg.Route == VoiceRoute.Local && !TryGetVisibleSpeaker(msg, out _)
            ? Loc.GetString("rucm-voice-unidentified")
            : msg.Name;
        if (msg.Route != VoiceRoute.Radio)
            _speakers[msg.Speaker] = new Speaker(name, msg.Route, msg.ChannelName, now, msg);
        if (IsMuted(msg.Speaker) || VoiceAudioBackend.Current is not { } backend)
            return;

        if (!_streams.TryGetValue(msg.Speaker, out var stream))
        {
            // Bound hardware sources when many players try to speak at once.
            if (_streams.Count >= 32)
                return;
            _streams.Add(msg.Speaker, stream = new VoicePlaybackStream(backend));
        }

        stream.Push(msg, now);
    }

    public override void FrameUpdate(float frameTime)
    {
        var now = _timing.RealTime;
        var radio = ActiveRadio;
        var channel = TunedChannel;
        if (_observedRadio == radio && radio != null && channel != _observedChannel && _clyde.IsFocused)
            Cue(920, 680, 0.055f);
        _observedRadio = radio;
        _observedChannel = channel;
        if (Transmitting == VoiceRoute.Radio)
            _transmitChannel = channel;
        if (Transmitting == VoiceRoute.Radio && radio == null && !HasHandheld)
            EndCapture();
        if (_previewParameters is { } live && live.Preset != EffectivePreset(live.Profile))
            RefreshPreview();
        UpdateInput(now);
        UpdateBrowser();
        if (_cue?.QueuedFrames == 0)
        {
            _cue.Dispose();
            _cue = null;
        }
        var highest = 0;
        foreach (var active in _streams.Values)
        {
            if (active.Level > 0.004f && active.LastPacket is { Route: VoiceRoute.Local } heard && now - active.LastHeard < TimeSpan.FromSeconds(0.35))
                highest = Math.Max(highest, heard.Priority);
        }
        var linked = radio != null && Linked;

        _expired.Clear();
        foreach (var (id, stream) in _streams)
        {
            if (!Active || stream.LastPacket?.Route == VoiceRoute.Ooc && !OocEnabled || now - stream.LastHeard > TimeSpan.FromSeconds(0.6))
            {
                stream.Dispose();
                _expired.Add(id);
                continue;
            }

            var pan = 0f;
            if (stream.LastPacket is { Route: VoiceRoute.Local, Muffled: false } packet
                && TryGetEntity(packet.Entity, out var entity)
                && TryComp<TransformComponent>(entity.Value, out var transform))
            {
                var relative = _transform.GetWorldPosition(transform) - _eye.CurrentEye.Position.Position;
                var right = _eye.CurrentEye.Rotation.RotateVec(relative);
                pan = Math.Clamp(right.X / 4f, -0.94f, 0.94f);
            }

            var duck = stream.LastPacket?.Route == VoiceRoute.Local
                ? VoiceFormat.PriorityGain(highest, stream.LastPacket?.Priority ?? 0) : 1f;
            stream.Update(now, pan, Volume * SpeakerVolume(id), duck, linked);
        }

        foreach (var id in _expired)
            _streams.Remove(id);
    }

    private void UpdateInput(TimeSpan now)
    {
        var allowed = Transmitting == VoiceRoute.Ooc ? CanSendOoc : CanTransmit;
        if (!_clyde.IsFocused || !Active && !LocalAudioActive || Transmitting != null && !allowed)
        {
            StopAllInput();
            return;
        }

        if (_samplePlayback is { } samplePlayback)
        {
            if (!samplePlayback.Update(Volume * 0.65f))
                EndCapture();
            return;
        }

        // Verify the actual binding before any gameplay packet leaves the queue.
        if (_radioHeld && !IsPttDown(CMUKeyFunctions.CMUTalkRadio))
            Hold(radio: true, held: false);
        if (_localHeld && !IsPttDown(CMUKeyFunctions.CMUTalkLocal))
            Hold(radio: false, held: false);

        if (_input?.Diagnostics.Failed == true)
        {
            StopAllInput();
            Status = "rucm-voice-no-microphone";
            _retryInputAt = now + TimeSpan.FromSeconds(3);
            return;
        }

        if (BrowserReady && Checking && now >= _checkUntil - TimeSpan.FromSeconds(7 - VoiceMicrophoneCheck.CalibrationFrames * VoiceFormat.FrameSeconds))
            Status = "rucm-voice-mic-listening";
        if (Checking && now >= _checkUntil)
        {
            Status = "rucm-voice-mic-too-quiet";
            EndCapture();
        }

        if (RecordingSample)
        {
            if (Diagnostics.RecordedSamples >= IVoiceInput.MaxRecordedSamples)
                EndCapture();
            return;
        }

        if (BrowserReady)
            return;

        if (_inputMode == VoiceInputMode.Idle)
        {
            // Warm only a focused, eligible character's microphone. The worker
            // retains the last 60 ms locally and has no network access.
            if (CanTransmit && now >= _retryInputAt)
                _input ??= VoiceAudioBackend.Current?.OpenInput(Device);
            else
                CloseInput();
            return;
        }

        if (_input is not { } input)
            return;

        if (Previewing)
        {
            _monitor ??= VoiceAudioBackend.Current?.OpenPlayback();
            if (_monitor is not { } monitor)
            {
                EndCapture();
                Status = "rucm-voice-no-playback";
                return;
            }
            var queued = monitor.QueuedFrames;
            while (queued < VoiceFormat.InputBufferFrames && input.TryRead(out var frame))
            {
                if (frame.Pcm == null)
                    continue;
                monitor.Queue(frame.Pcm);
                queued++;
            }
            if (queued != 0)
                monitor.Play(0, Volume * 0.65f);
            return;
        }

        if (_captureRoute is not { } route || !Checking && !allowed)
            return;

        // Robust owns its connection state on this thread. The bounded queue
        // permits a single existing server-sized burst after a short frame stall.
        for (var i = 0; i < VoiceFormat.InputBufferFrames && input.TryRead(out var frame); i++)
        {
            if (frame.Packet == null)
                continue;
            if (!Checking && Sidetone && VoiceAudioBackend.Current is { } backend)
            {
                _monitor ??= backend.OpenPlayback();
                _sidetoneDecoder ??= backend.CreateDecoder();
                if (_sidetoneDecoder.Decode(frame.Packet, _sidetoneFrame, false) && _monitor is { QueuedFrames: < 4 })
                {
                    _monitor.Queue(_sidetoneFrame);
                    _monitor.Play(0, Volume * 0.32f);
                }
            }
            _net.ClientSendMessage(new MsgVoiceUpload
            {
                Route = route,
                Speech = Speech,
                Stream = _stream,
                Sequence = frame.Sequence,
                RadioChannel = _transmitChannel,
                Audio = frame.Packet,
            });
            if (Checking && ++_checkFramesSent >= VoiceMicrophoneCheck.CalibrationFrames)
                Status = "rucm-voice-mic-listening";
        }
    }

    internal readonly record struct Activity(Guid Speaker, string Name, string Channel, VoiceRoute Route, float Level, bool Transmit,
        MsgVoicePlayback? Packet = null);

    internal bool MayFadeActivity(Activity activity)
    {
        if (activity.Transmit || activity.Route != VoiceRoute.Local)
            return activity.Transmit || !IsMuted(activity.Speaker);

        var packet = _streams.TryGetValue(activity.Speaker, out var stream) ? stream.LastPacket : activity.Packet;
        return !IsMuted(activity.Speaker) && packet is { Route: VoiceRoute.Local } && TryGetVisibleSpeaker(packet, out _);
    }

    internal IEnumerable<Activity> GetActivity()
    {
        if (Transmitting is { } transmitting && transmitting != VoiceRoute.Ooc && _players.LocalEntity is { } body)
        {
            var channel = transmitting == VoiceRoute.Radio
                ? GetTransmitChannel()
                : "";
            yield return new Activity(Guid.Empty, Name(body), channel, transmitting, Diagnostics.Output.Rms, true);
        }

        foreach (var (id, stream) in _streams)
        {
            if (stream.LastPacket is not { } packet || packet.Route == VoiceRoute.Radio || stream.Level < 0.001f)
                continue;
            if (packet.Route == VoiceRoute.Local && !TryGetVisibleSpeaker(packet, out _))
                continue;
            yield return new Activity(id, packet.Name, packet.ChannelName, packet.Route, stream.Level, false, packet);
        }

        // Muted reception retains the channel activity so the same button can unmute the speaker.
        // Local activity is still restricted to characters actually visible to the listener.
        var now = _timing.RealTime;
        foreach (var (id, speaker) in _speakers)
        {
            if (!BrowserReady && !IsMuted(id) || now - speaker.LastHeard > TimeSpan.FromMilliseconds(350))
                continue;
            if (speaker.Route == VoiceRoute.Local && !TryGetVisibleSpeaker(speaker.Packet, out _))
                continue;
            yield return new Activity(id, speaker.Name, speaker.Channel, speaker.Route, IsMuted(id) ? 0 : 0.2f, false, speaker.Packet);
        }
    }

    internal string GetTransmitChannel()
    {
        var channel = Transmitting == VoiceRoute.Radio ? _transmitChannel : _legacyChannel;
        if (!HasHandheld && ActiveRadio is { } radio && TryComp(radio, out EncryptionKeyHolderComponent? keys))
        {
            if (HasComp<PortableRadioComponent>(radio))
                channel = _portableRadios.GetChannel(radio, keys);
            else if (channel.Length == 0)
                channel = keys.DefaultChannel ?? "";
        }
        return _protos.TryIndex<RadioChannelPrototype>(channel, out var prototype)
            ? prototype.LocalizedName : Loc.GetString("rucm-voice-radio");
    }

    private bool TryGetVisibleSpeaker(MsgVoicePlayback packet, out EntityUid entity)
    {
        entity = default;
        if (packet.Muffled || _players.LocalEntity is not { } listener
            || !TryGetEntity(packet.Entity, out var speaker)
            || !TryComp<SpriteComponent>(speaker.Value, out var sprite)
            || !sprite.AddToTree
            || sprite.Color.A < 0.5f
            || !sprite.AllLayers.Any(layer => layer.Visible && layer.Color.A >= 0.25f)
            || _tags.HasTag(speaker.Value, HideContextMenu)
            || HasComp<ThermalCloakUserComponent>(speaker.Value)
            || HasComp<EntityActiveInvisibleComponent>(speaker.Value)
            || HasComp<XenoActiveInvisibleComponent>(speaker.Value)
            || HasComp<XenoHiddenComponent>(speaker.Value)
            || !TryComp<TransformComponent>(speaker.Value, out var transform))
        {
            return false;
        }

        var position = _transform.GetMapCoordinates(speaker.Value, xform: transform);
        if (_eye.CurrentEye.Position.MapId != position.MapId
            || !_eye.GetWorldViewbounds().Contains(position.Position)
            || !_examine.CanExamine(listener, speaker.Value))
        {
            return false;
        }

        entity = speaker.Value;
        return true;
    }

    internal IEnumerable<(EntityUid Entity, float Level, SpeechLevel Speech)> VisibleTalkers()
    {
        if (Transmitting == VoiceRoute.Local && _players.LocalEntity is { } local)
        {
            var level = BrowserReady ? 0.18f : Diagnostics.Output.Rms; // Browser mic levels stay on the device.
            if (level > 0.001f)
                yield return (local, level, Speech);
        }

        if (BrowserReady)
        {
            var now = _timing.RealTime;
            foreach (var (id, speaker) in _speakers)
            {
                if (speaker.Route == VoiceRoute.Local && !IsMuted(id)
                    && now - speaker.LastHeard < TimeSpan.FromMilliseconds(350)
                    && TryGetVisibleSpeaker(speaker.Packet, out var entity))
                    yield return (entity, 0.18f, speaker.Packet.Speech);
            }
            yield break;
        }

        foreach (var stream in _streams.Values)
        {
            if (stream.LastPacket is { Route: VoiceRoute.Local } packet && stream.Level > 0.001f
                && TryGetVisibleSpeaker(packet, out var entity))
            {
                yield return (entity, stream.Level, packet.Speech);
            }
        }
    }
}
