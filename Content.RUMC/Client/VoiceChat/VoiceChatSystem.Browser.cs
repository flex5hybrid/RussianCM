using System.Linq;
using Content.Shared._RuCM.VoiceChat;
using Robust.Client.UserInterface;

namespace Content.Client._RuCM.VoiceChat;

public sealed partial class VoiceChatSystem
{
    [Dependency] private IUriOpener _browser = default!;
    private TimeSpan _nextBrowserControl;
    private TimeSpan _requestedUntil;
    private VoicePresetId _browserPreset;
    private ushort _tools;
    internal int DeviceCount => _tools & 31;
    internal int BrowserDevice => (_tools >> 8) & 31;
    internal bool CanRecord => (_tools & 32) != 0;
    internal bool BrowserRecording => (_tools & 64) != 0;
    internal bool BrowserSample => (_tools & 128) != 0;
    internal bool BrowserPlaying => (_tools & 8192) != 0;

    internal void UseBrowserTool(int action)
    {
        if (BrowserMic && _inputMode == VoiceInputMode.Idle && action is >= 0 and <= 33)
            RaiseNetworkEvent(new BrowserVoiceTool((byte) action));
    }

    internal bool BrowserMode => VoiceAudioBackend.Current == null;
    internal bool BrowserReady { get; private set; }
    internal bool BrowserMic { get; private set; }
    internal string BrowserOrigin => _cfg.GetCVar(VoiceChatConfig.BrowserOrigin);
    internal bool BrowserConfigured => BrowserOrigin.StartsWith("https://", StringComparison.Ordinal);

    internal void ToggleBrowser()
    {
        if (!BrowserMode || !Active || !BrowserConfigured)
            return;
        StopAllInput();
        _requestedUntil = BrowserReady ? TimeSpan.Zero : _timing.RealTime + TimeSpan.FromSeconds(10);
        RaiseNetworkEvent(new BrowserVoicePair(BrowserReady));
    }

    private void OnBrowserState(BrowserVoiceState state)
    {
        if (!BrowserMode || !Active)
            return;
        BrowserReady = state.Connected;
        BrowserMic = BrowserReady && state.Microphone;
        _tools = BrowserMic ? state.Tools : (ushort) 0;
        if (!BrowserMic)
            StopAllInput();
        _nextBrowserControl = TimeSpan.Zero;
        if (_requestedUntil > _timing.RealTime && state.Ticket is { Length: 64 } && BrowserConfigured)
        {
            try
            {
                _browser.OpenUri(BrowserOrigin + "/#" + state.Ticket);
            }
            catch (ArgumentException)
            {
                Status = "rucm-voice-client-required";
            }
        }
        _requestedUntil = TimeSpan.Zero;
    }

    private void UpdateBrowser(bool force = false)
    {
        if (!BrowserReady || !Active || _shuttingDown || !force && _timing.RealTime < _nextBrowserControl)
            return;
        _nextBrowserControl = _timing.RealTime + TimeSpan.FromMilliseconds(350);
        var p = EffectivePreset(_inputMode == VoiceInputMode.Idle ? CharacterPreset : _browserPreset);
        var adjusted = _volumes.Take(512).ToArray();
        RaiseNetworkEvent(new BrowserVoiceControl
        {
            Route = _captureRoute is { } route ? (byte) route
                : PreviewRaw ? (byte) 254 : Previewing ? (byte) 253 : (byte) 255,
            Speech = (byte) Speech,
            Stream = _stream,
            Channel = TunedChannel,
            Adjusted = adjusted.Select(p => p.Key).ToArray(),
            Gains = adjusted.Select(p => p.Value).ToArray(),
            Muted = Muted.Take(512).ToArray(),
            Settings = [Volume, InputGain, AutomaticGain ? 1 : 0, NoiseSuppression ? 1 : 0,
                Sidetone ? 1 : 0, Linked ? 1 : 0, p.Pitch, p.Formants, p.Texture, p.Gain - p.Eq.HeadroomDb(),
                p.Eq.Bass, p.Eq.Body, p.Eq.LowMid, p.Eq.Mid, p.Eq.Presence, p.Eq.Air, (float) Speech],
        });
    }
}
