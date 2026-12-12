using Content.Shared._RuCM.VoiceChat;

namespace Content.Client._RuCM.VoiceChat;

/// <summary>Small reorder buffer with Opus loss concealment and a bounded playback queue.</summary>
internal sealed class VoicePlaybackStream : IDisposable
{
    private const int JitterFrames = VoiceFormat.PlaybackBufferFrames;
    private const int MaxAhead = VoiceFormat.PlaybackBufferFrames * 2;
    private readonly IVoiceAudioBackend _audio;
    private readonly IVoiceDecoder _decoder;
    private readonly Dictionary<ushort, byte[]> _pending = new();
    private readonly short[] _pcm = new short[VoiceFormat.FrameSamples];
    private IVoicePlayback? _playback;
    private ushort _stream;
    private ushort _next;
    private TimeSpan _bufferingSince;
    private bool _started;
    private bool _received;
    private float _lowPass;
    private float _highPassMemory;
    private float _meter;
    private float _humPhase;
    private float _duck = 1f;
    private TimeSpan _lastUpdate;
    private int _radioFrames;
    private float _reception = 1f;
    private float _static;
    private bool _squelchOpen;
    private uint _noise = 0x12345678;

    public MsgVoicePlayback? LastPacket { get; private set; }
    public TimeSpan LastHeard { get; private set; }
    public float Level => _meter;

    public VoicePlaybackStream(IVoiceAudioBackend audio)
    {
        _audio = audio;
        _decoder = audio.CreateDecoder();
    }

    public void Push(MsgVoicePlayback msg, TimeSpan now)
    {
        var streamDelta = unchecked((short) (msg.Stream - _stream));
        if (_received && streamDelta < 0)
            return;
        if (!_received || streamDelta > 0)
        {
            Reset(msg.Sequence, now);
            _stream = msg.Stream;
            _received = true;
        }

        var ahead = unchecked((short) (msg.Sequence - _next));
        if (!_started && ahead is >= -JitterFrames and < 0)
        {
            _next = msg.Sequence;
            ahead = 0;
        }

        if (ahead < 0)
            return;
        if (ahead > MaxAhead)
            Reset(msg.Sequence, now);

        if (!_pending.TryAdd(msg.Sequence, msg.Audio))
            return;

        LastPacket = msg;
        LastHeard = now;
    }

    public void Update(TimeSpan now, float pan, float volume, float duck = 1f, bool linked = false)
    {
        if (LastPacket is not { } packet)
            return;

        var elapsed = (float) (now - _lastUpdate).TotalSeconds;
        _lastUpdate = now;
        _meter *= MathF.Exp(-5f * elapsed);
        var buffered = _playback?.QueuedFrames ?? 0;
        if (_pending.Count == 0 && buffered == 0 && _started)
        {
            _started = false;
            _bufferingSince = now;
        }

        if (!_started && _pending.Count < JitterFrames && now - _bufferingSince < TimeSpan.FromMilliseconds(VoiceFormat.FrameSeconds * 1000 * JitterFrames))
            return;
        if (_pending.Count == 0 && buffered == 0)
            return;

        _playback ??= _audio.OpenPlayback();
        if (_playback == null)
            return;

        if (packet.Route == VoiceRoute.Radio && !_squelchOpen && _pending.Count > 0)
        {
            _playback.Queue(RadioSound.Key(true));
            _squelchOpen = true;
            buffered++;
        }
        while (buffered < JitterFrames && _pending.Count > 0)
        {
            if (_pending.Remove(_next, out var frame))
            {
                Decode(frame, false);
            }
            else
            {
                if (buffered > 1)
                    break;
                var following = unchecked((ushort) (_next + 1));
                if (_pending.TryGetValue(following, out var redundancy))
                    Decode(redundancy, true);
                else
                    Decode([], false);
            }

            _next++;
            _meter = MathF.Max(_meter, VoiceFormat.GetSignalLevel(_pcm));
            ApplyPlaybackEffects(packet.Route, packet.Muffled, linked);
            _playback.Queue(_pcm);
            buffered++;
        }

        if (_squelchOpen && _pending.Count == 0 && buffered < JitterFrames
            && now - LastHeard > TimeSpan.FromMilliseconds(100))
        {
            _playback.Queue(RadioSound.Key(false));
            _squelchOpen = false;
        }
        _started = true;
        _duck += (duck - _duck) * (1f - MathF.Exp(-elapsed * (duck < _duck ? 25f : 5f)));
        var scale = VoiceFormat.SpeechGain(packet.Speech);
        _playback.Play(pan, packet.Gain / 255f * volume * scale * _duck);
    }

    private void Decode(ReadOnlySpan<byte> data, bool recoverPrevious)
    {
        if (data is [0])
        {
            for (var i = 0; i < _pcm.Length; i++)
            {
                var t = _humPhase;
                _pcm[i] = (short) ((MathF.Sin(t) + 0.34f * MathF.Sin(2 * t)) * (2900 + 1400 * MathF.Sin(t / 49)));
                _humPhase += 0.017f + 0.001f * MathF.Sin(t / 74);
            }
            return;
        }
        if (!_decoder.Decode(data, _pcm, recoverPrevious)
            && !_decoder.Decode([], _pcm, false))
        {
            Array.Clear(_pcm);
        }
    }

    private void ApplyPlaybackEffects(VoiceRoute route, bool muffled, bool linked)
    {
        var radio = route == VoiceRoute.Radio;
        if (!radio && !muffled)
            return;

        // Short fades at irregular intervals, never a full dropout.
        var fade = radio && ++_radioFrames > 25 && (_noise >> 25) == 0;
        var target = fade ? 0.38f : 1f;
        for (var i = 0; i < _pcm.Length; i++)
        {
            var input = _pcm[i];
            _lowPass += ((radio ? (linked ? 0.62f : 0.36f) : 0.11f) * (input - _lowPass));
            var output = _lowPass;
            if (radio)
            {
                _highPassMemory += 0.039f * (_lowPass - _highPassMemory);
                _noise = unchecked(_noise * 1664525 + 1013904223);
                var noise = (_noise >> 16) / 65535f - 0.5f;
                _static += 0.38f * (noise - _static);
                _reception += (target - _reception) * 0.009f;
                var band = (output - _highPassMemory) * 1.55f;
                var compressed = band / (1 + MathF.Abs(band) / 23000f);
                output = compressed * _reception + _static * ((linked ? 140f : 490f) + 2300f * (1 - _reception));
            }

            _pcm[i] = (short) Math.Clamp(output, short.MinValue, short.MaxValue);
        }
    }

    private void Reset(ushort sequence, TimeSpan now)
    {
        _playback?.Dispose();
        _playback = null;
        _pending.Clear();
        _decoder.Reset();
        _next = sequence;
        _bufferingSince = _lastUpdate = now;
        _started = false;
        _squelchOpen = false;
        _radioFrames = 0;
        _reception = 1f;
        _lowPass = _highPassMemory = _meter = 0;
    }

    public void Dispose()
    {
        _playback?.Dispose();
        _decoder.Dispose();
    }
}
