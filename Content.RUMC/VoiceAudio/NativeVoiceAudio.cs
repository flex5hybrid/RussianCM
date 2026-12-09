using Concentus;
using Concentus.Enums;
using Content.Shared._RuCM.VoiceChat;
using OpenTK.Audio.OpenAL;

namespace Content.RuCM.VoiceAudio;

/// <summary>Uses the installed client's OpenAL device and listener context.</summary>
public sealed class NativeVoiceAudio : IVoiceAudioBackend
{
    public IReadOnlyList<string> GetCaptureDevices()
    {
        try
        {
            return ALC.GetString(AlcGetStringList.CaptureDeviceSpecifier).ToArray();
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return Array.Empty<string>();
        }
    }

    public IVoiceInput OpenInput(string device) => new VoiceCaptureWorker(
        () => OpenCapture(device), CreateEncoder);

    private static IVoiceCapture? OpenCapture(string device)
    {
        try
        {
            var capture = ALC.CaptureOpenDevice(
                string.IsNullOrEmpty(device) ? null : device,
                VoiceFormat.SampleRate,
                ALFormat.Mono16,
                VoiceFormat.FrameSamples * 10);

            if (capture.Equals(default(ALCaptureDevice)))
                return null;

            ALC.CaptureStart(capture);
            return new Capture(capture);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    public IVoicePlayback? OpenPlayback()
    {
        if (ALC.GetCurrentContext().Equals(default(ALContext)))
            return null;

        var source = AL.GenSource();
        if (source == 0)
            return null;

        return new Playback(source);
    }

    public IVoiceEncoder CreateEncoder() => new Encoder();
    public IVoiceDecoder CreateDecoder() => new Decoder();

    private sealed class Capture(ALCaptureDevice device) : IVoiceCapture
    {
        public int SamplesAvailable => ALC.GetInteger(device, AlcGetInteger.CaptureSamples);

        public void Read(short[] frame) => ALC.CaptureSamples(device, frame, VoiceFormat.FrameSamples);

        public void Dispose()
        {
            ALC.CaptureStop(device);
            ALC.CaptureCloseDevice(device);
        }
    }

    private sealed class Playback : IVoicePlayback
    {
        private readonly int _source;
        private readonly int[] _buffers;
        private readonly Stack<int> _available;
        private int _queued;

        public Playback(int source)
        {
            _source = source;
            _buffers = AL.GenBuffers(VoiceFormat.PlaybackBufferFrames + 2);
            _available = new Stack<int>(_buffers);
            AL.Source(_source, ALSourceb.SourceRelative, true);
            AL.Source(_source, ALSourcef.RolloffFactor, 0f);
            AL.Source(_source, ALSource3f.Position, 0f, 0f, -1f);
        }

        public int QueuedFrames
        {
            get
            {
                AL.GetSource(_source, ALGetSourcei.BuffersProcessed, out var count);
                for (var i = 0; i < count; i++)
                {
                    _available.Push(AL.SourceUnqueueBuffer(_source));
                    _queued--;
                }
                return _queued;
            }
        }

        public void Queue(ReadOnlySpan<short> pcm)
        {
            if (!_available.TryPop(out var buffer))
                return;
            AL.BufferData(buffer, ALFormat.Mono16, pcm, VoiceFormat.SampleRate);
            AL.SourceQueueBuffer(_source, buffer);
            _queued++;
        }

        public void Play(float pan, float volume)
        {
            AL.Source(_source, ALSource3f.Position, pan, 0f, -MathF.Sqrt(1f - pan * pan));
            AL.Source(_source, ALSourcef.Gain, volume);
            AL.GetSource(_source, ALGetSourcei.SourceState, out var state);
            if (_queued > 0 && state != (int) ALSourceState.Playing)
                AL.SourcePlay(_source);
        }

        public void Dispose()
        {
            AL.SourceStop(_source);
            AL.DeleteSource(_source);
            AL.DeleteBuffers(_buffers);
        }
    }

    private sealed class Encoder : IVoiceEncoder
    {
        private readonly IOpusEncoder _opus = OpusCodecFactory.CreateEncoder(VoiceFormat.SampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);

        public Encoder()
        {
            _opus.Bitrate = 32000;
            _opus.Complexity = 7;
            _opus.UseInbandFEC = true;
            _opus.PacketLossPercent = 8;
        }

        public byte[] Encode(ReadOnlySpan<short> pcm)
        {
            Span<byte> packet = stackalloc byte[VoiceFormat.MaxPacketSize];
            var length = _opus.Encode(pcm, VoiceFormat.FrameSamples, packet, packet.Length);
            return packet[..length].ToArray();
        }

        public void Reset() => _opus.ResetState();

        public void Dispose() => _opus.Dispose();
    }

    private sealed class Decoder : IVoiceDecoder
    {
        private readonly IOpusDecoder _opus = OpusCodecFactory.CreateDecoder(VoiceFormat.SampleRate, 1);

        public bool Decode(ReadOnlySpan<byte> packet, Span<short> pcm, bool recoverPrevious)
        {
            try
            {
                return _opus.Decode(packet, pcm, pcm.Length, recoverPrevious) == pcm.Length;
            }
            catch (OpusException)
            {
                return false;
            }
        }

        public void Reset() => _opus.ResetState();

        public void Dispose() => _opus.Dispose();
    }
}
