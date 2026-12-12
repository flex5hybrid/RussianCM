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
        var p = GetPreset(_inputMode == VoiceInputMode.Idle ? CharacterPreset : _browserPreset);
        RaiseNetworkEvent(new BrowserVoiceControl
        {
            Route = _captureRoute is { } route ? (byte) route
                : PreviewRaw ? (byte) 254 : Previewing ? (byte) 253 : (byte) 255,
            Speech = (byte) Speech,
            Stream = _stream,
            Channel = TunedChannel,
            Muted = Muted.Take(512).ToArray(),
            Settings = [Volume, InputGain, AutomaticGain ? 1 : 0, NoiseSuppression ? 1 : 0,
                Sidetone ? 1 : 0, Linked ? 1 : 0, p.Pitch, p.Formants, p.Texture, p.Gain,
                p.Eq.Bass, p.Eq.Body, p.Eq.LowMid, p.Eq.Mid, p.Eq.Presence, p.Eq.Air, (float) Speech],
        });
    }
}
