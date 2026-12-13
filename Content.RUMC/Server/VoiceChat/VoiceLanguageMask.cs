using Concentus;
using Concentus.Enums;
using Content.Shared._RuCM.VoiceChat;

namespace Content.Server._RuCM.VoiceChat;

/// <summary>Generates one replacement Opus frame per speaker, shared by all non-speakers of the language.</summary>
internal sealed class VoiceLanguageMask : IDisposable
{
    private static readonly byte[] Hum = [0];
    private IOpusDecoder? _decoder;
    private IOpusEncoder? _encoder;
    private ushort _stream;
    private ushort _sequence;
    private float _phase;
    private float _pitch = 150;
    private float _amplitude;
    private int _syllable;
    private int _age;
    private readonly Random _random = new();

    internal byte[] Select(MsgVoiceUpload frame, bool gagged, bool understands, ref byte[]? replacement)
    {
        if (gagged)
            return Hum;
        if (understands || frame.Route is not (VoiceRoute.Local or VoiceRoute.Radio))
            return frame.Audio;
        return replacement ??= Generate(frame);
    }

    private byte[] Generate(MsgVoiceUpload frame)
    {
        try
        {
            _decoder ??= OpusCodecFactory.CreateDecoder(VoiceFormat.SampleRate, 1);
            if (_encoder == null)
            {
                _encoder = OpusCodecFactory.CreateEncoder(VoiceFormat.SampleRate, 1, OpusApplication.OPUS_APPLICATION_VOIP);
                _encoder.Bitrate = 20000;
                _encoder.Complexity = 2;
            }

            if (frame.Stream != _stream || frame.Sequence != unchecked((ushort) (_sequence + 1)))
            {
                _decoder.ResetState();
                _encoder.ResetState();
                _amplitude = 0;
                _pitch = 150;
                _age = 0;
            }
            _stream = frame.Stream;
            _sequence = frame.Sequence;

            Span<short> pcm = stackalloc short[VoiceFormat.FrameSamples];
            if (_decoder.Decode(frame.Audio, pcm, pcm.Length, false) != pcm.Length)
                return Hum;

            var level = VoiceFormat.GetSignalLevel(pcm);
            if (level > 0.004f)
                _pitch += 0.4f * (EstimatePitch(pcm, _pitch) - _pitch);

            // No original samples, spectrum or phonemes enter the outgoing encoder.
            Span<short> synthetic = stackalloc short[VoiceFormat.FrameSamples];
            Synthesize(synthetic, level < 0.002f ? 0 : MathF.Min(level, 0.36f));
            Span<byte> encoded = stackalloc byte[VoiceFormat.MaxPacketSize];
            var length = _encoder.Encode(synthetic, synthetic.Length, encoded, encoded.Length);
            return length > 0 ? encoded[..length].ToArray() : Hum;
        }
        catch (OpusException)
        {
            return Hum;
        }
    }

    // Downsample to 4 kHz before looking for a repeating period between 80 and 333 Hz.
    private static float EstimatePitch(ReadOnlySpan<short> pcm, float fallback)
    {
        Span<float> samples = stackalloc float[VoiceFormat.FrameSamples / 12];
        for (var i = 0; i < samples.Length; i++)
        {
            var sum = 0;
            for (var j = 0; j < 12; j++)
                sum += pcm[i * 12 + j];
            samples[i] = sum / 12f;
        }

        var best = 0.55f;
        for (var lag = 12; lag <= 50; lag++)
        {
            float cross = 0, power = 1;
            for (var i = lag; i < samples.Length; i++)
            {
                var a = samples[i];
                var b = samples[i - lag];
                cross += a * b;
                power += a * a + b * b;
            }
            var score = 2 * cross / power - lag * 0.002f;
            if (score <= best)
                continue;
            best = score;
            fallback = 4000f / lag;
        }
        return fallback;
    }

    private void Synthesize(Span<short> output, float level)
    {
        if (_age == 0)
            _syllable = _random.Next(4);
        var (low, high) = _syllable switch
        {
            0 => (3, 8),
            1 => (5, 9),
            2 => (2, 13),
            _ => (4, 6),
        };
        for (var i = 0; i < output.Length; i++)
        {
            _amplitude += (level - _amplitude) * 0.006f;
            _phase += MathF.Tau * _pitch / VoiceFormat.SampleRate;
            if (_phase >= MathF.Tau)
                _phase -= MathF.Tau;
            var progress = (_age + (float) i / output.Length) / 8f;
            var vowel = MathF.Sin(MathF.PI * progress);
            var voice = MathF.Sin(_phase) + 0.48f * MathF.Sin(2 * _phase)
                + vowel * (0.76f * MathF.Sin(low * _phase) + 0.45f * MathF.Sin(high * _phase));
            output[i] = (short) Math.Clamp(voice * (0.5f + 0.65f * vowel) * _amplitude * 32767, -32767, 32767);
        }
        _age = (_age + 1) % 8;
    }

    public void Dispose()
    {
        _decoder?.Dispose();
        _encoder?.Dispose();
    }
}
