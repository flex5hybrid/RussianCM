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
    private TimeSpan _lastUpdate;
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

    public void Update(TimeSpan now, float pan, float volume)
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
            ApplyPlaybackEffects(packet.Route, packet.Muffled);
            _playback.Queue(_pcm);
            buffered++;
        }

        _started = true;
        _playback.Play(pan, packet.Gain / 255f * volume);
    }

    private void Decode(ReadOnlySpan<byte> data, bool recoverPrevious)
    {
        if (!_decoder.Decode(data, _pcm, recoverPrevious)
            && !_decoder.Decode([], _pcm, false))
        {
            Array.Clear(_pcm);
        }
    }

    private void ApplyPlaybackEffects(VoiceRoute route, bool muffled)
    {
        var radio = route == VoiceRoute.Radio;
        if (!radio && !muffled)
            return;

        for (var i = 0; i < _pcm.Length; i++)
        {
            var input = _pcm[i];
            _lowPass += ((radio ? 0.36f : 0.11f) * (input - _lowPass));
            var output = _lowPass;
            if (radio)
            {
                _highPassMemory += 0.039f * (_lowPass - _highPassMemory);
                _noise = unchecked(_noise * 1664525 + 1013904223);
                var noise = (_noise >> 16) / 65535f - 0.5f;
                output = (output - _highPassMemory) * 1.35f + noise * 180f;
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
        _lowPass = _highPassMemory = _meter = 0;
    }

    public void Dispose()
    {
        _playback?.Dispose();
        _decoder.Dispose();
    }
}
