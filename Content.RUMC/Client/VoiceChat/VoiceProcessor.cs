using System.Numerics;
using Content.Shared._RuCM.VoiceChat;

namespace Content.Client._RuCM.VoiceChat;

/// <summary>Streaming voice processing at 48 kHz. Every input frame produces the same number of samples.</summary>
internal sealed class VoiceProcessor
{
    private readonly VoicePitchShifter _shifter = new();
    private float _lastInput;
    private float _highPass;
    private float _energy;
    private float _body;
    private float _cycle;
    private float _gain = 1;

    public void Reset()
    {
        _shifter.Reset();
        _lastInput = _highPass = _body = _energy = _cycle = 0;
        _gain = 1;
    }

    public void Process(Span<short> pcm, VoicePreset preset, VoicePresetId profile)
    {
        var pitch = MathF.Pow(2f, preset.Pitch / 12f);
        var formants = MathF.Pow(2f, preset.Formants / 12f);
        var inputGain = MathF.Pow(10f, preset.Gain / 20f);
        var spectralShift = preset.Pitch != 0 || preset.Formants != 0;
        var modulationHz = profile == VoicePresetId.Xeno ? 71f : 39f;

        for (var i = 0; i < pcm.Length; i++)
        {
            var input = pcm[i] / 32768f;
            // Remove rumble and smoothly suppress the idle microphone noise floor.
            _highPass = 0.9902f * (_highPass + input - _lastInput);
            _lastInput = input;
            _energy += (MathF.Abs(_highPass) - _energy) * 0.005f;
            var gate = Math.Clamp((_energy - 0.001f) / 0.01f, 0.13f, 1f);
            var sample = _highPass * gate;

            if (spectralShift)
                sample = _shifter.Process(sample, pitch, formants);

            // Mix a modulated layer with the dry voice so consonants remain intelligible.
            _body += (sample - _body) * 0.10f;
            _cycle += modulationHz * MathF.Tau / VoiceFormat.SampleRate;
            if (_cycle > MathF.Tau)
                _cycle -= MathF.Tau;
            var grit = MathF.Sin(_cycle) * (0.7f * sample + 0.3f * _body);
            sample = (sample * (1f - 0.32f * preset.Texture) + grit * preset.Texture) * inputGain;

            // Fast attack and slow release keep loud clips from dominating the conversation.
            var targetGain = MathF.Min(1f, 0.48f / MathF.Max(0.48f, MathF.Abs(sample)));
            _gain += (targetGain - _gain) * (targetGain < _gain ? 0.19f : 0.0007f);
            pcm[i] = (short) Math.Clamp(sample * _gain * 32768f, short.MinValue, short.MaxValue);
        }
    }
}

/// <summary>Phase vocoder with independently warped spectral envelope and fixed-duration overlap-add.</summary>
internal sealed class VoicePitchShifter
{
    private const int Size = 1024;
    private const int Hop = Size / 4;
    private const int Bins = Size / 2 + 1;
    private static readonly float[] Window = BuildWindow();
    private static readonly Complex[] Twiddles = BuildTwiddles();
    private static readonly int[] BitReversed = BuildBitReversed();

    private readonly float[] _input = new float[Size];
    private readonly float[] _output = new float[Size];
    private readonly Complex[] _spectrum = new Complex[Size];
    private readonly double[] _previousPhase = new double[Bins];
    private readonly double[] _outputPhase = new double[Bins];
    private readonly double[] _frequencies = new double[Bins];
    private readonly double[] _magnitude = new double[Bins];
    private readonly double[] _logPrefix = new double[Bins + 1];
    private readonly double[] _envelope = new double[Bins];
    private int _cursor;
    private int _untilHop = Hop;
    private bool _primed;

    public float Process(float sample, float pitch, float formants)
    {
        var output = _output[_cursor];
        _output[_cursor] = 0;
        _input[_cursor] = sample;
        _cursor = (_cursor + 1) & (Size - 1);
        if (--_untilHop == 0)
        {
            Transform(pitch, formants);
            _untilHop = Hop;
        }

        return output;
    }

    public void Reset()
    {
        Array.Clear(_input);
        Array.Clear(_output);
        Array.Clear(_previousPhase);
        Array.Clear(_outputPhase);
        _cursor = 0;
        _untilHop = Hop;
        _primed = false;
    }

    private void Transform(float pitch, float formants)
    {
        for (var i = 0; i < Size; i++)
            _spectrum[i] = _input[(_cursor + i) & (Size - 1)] * Window[i];
        Fft(_spectrum, false);

        for (var bin = 0; bin < Bins; bin++)
        {
            var magnitude = _spectrum[bin].Magnitude;
            var phase = _spectrum[bin].Phase;
            var expected = Math.Tau * Hop * bin / Size;
            var correction = _primed ? Math.IEEERemainder(phase - _previousPhase[bin] - expected, Math.Tau) : 0;
            _frequencies[bin] = expected + correction;
            _previousPhase[bin] = phase;
            _magnitude[bin] = magnitude;
            _logPrefix[bin + 1] = _logPrefix[bin] + Math.Log(Math.Max(0.0001, magnitude));
        }

        // Smooth the log spectrum over several harmonics to isolate the vocal tract envelope.
        for (var bin = 0; bin < Bins; bin++)
        {
            var width = Math.Clamp(bin / 12, 5, 22);
            var first = Math.Max(0, bin - width);
            var last = Math.Min(Bins, bin + width + 1);
            _envelope[bin] = (_logPrefix[last] - _logPrefix[first]) / (last - first);
        }

        Array.Clear(_spectrum);
        for (var bin = 1; bin < Bins - 1; bin++)
        {
            var origin = bin / pitch;
            if (origin >= Bins - 1)
                break;

            if (_primed)
            {
                // Advance by the instantaneous source frequency plus the fractional bin offset.
                _outputPhase[bin] = Math.IEEERemainder(
                    _outputPhase[bin] + Interpolate(_frequencies, origin) * pitch,
                    Math.Tau);
            }
            else
            {
                _outputPhase[bin] = _previousPhase[(int) MathF.Round(origin)];
            }

            var desiredEnvelope = Interpolate(_envelope, bin / formants);
            var originalEnvelope = Interpolate(_envelope, origin);
            var magnitude = Interpolate(_magnitude, origin) * Math.Exp(Math.Clamp(desiredEnvelope - originalEnvelope, -1.4, 1.4));
            _spectrum[bin] = Complex.FromPolarCoordinates(magnitude, _outputPhase[bin]);
            _spectrum[Size - bin] = Complex.Conjugate(_spectrum[bin]);
        }

        _primed = true;
        Fft(_spectrum, true);
        // Four overlaps of the squared Hann window sum to 1.5.
        for (var i = 0; i < Size; i++)
            _output[(_cursor + i) & (Size - 1)] += (float) _spectrum[i].Real * Window[i] / (Size * 1.5f);
    }

    private static double Interpolate(double[] values, float index)
    {
        var low = Math.Min((int) index, values.Length - 2);
        var fraction = Math.Clamp(index - low, 0f, 1f);
        return values[low] + (values[low + 1] - values[low]) * fraction;
    }

    private static void Fft(Complex[] values, bool inverse)
    {
        for (var i = 0; i < Size; i++)
        {
            var j = BitReversed[i];
            if (i < j)
                (values[i], values[j]) = (values[j], values[i]);
        }

        for (var width = 2; width <= Size; width *= 2)
        {
            var half = width / 2;
            var step = Size / width;
            for (var first = 0; first < Size; first += width)
            {
                for (var j = 0; j < half; j++)
                {
                    var twiddle = Twiddles[j * step];
                    if (inverse)
                        twiddle = Complex.Conjugate(twiddle);
                    var even = values[first + j];
                    var odd = values[first + j + half] * twiddle;
                    values[first + j] = even + odd;
                    values[first + j + half] = even - odd;
                }
            }
        }
    }

    private static float[] BuildWindow()
    {
        var window = new float[Size];
        for (var i = 0; i < Size; i++)
            window[i] = 0.5f - 0.5f * MathF.Cos(MathF.Tau * i / Size);
        return window;
    }

    private static Complex[] BuildTwiddles()
    {
        var twiddles = new Complex[Size / 2];
        for (var i = 0; i < twiddles.Length; i++)
            twiddles[i] = Complex.FromPolarCoordinates(1, -Math.Tau * i / Size);
        return twiddles;
    }

    private static int[] BuildBitReversed()
    {
        var indices = new int[Size];
        for (var i = 1; i < indices.Length; i++)
            indices[i] = (indices[i / 2] / 2) | (i % 2 * Size / 2);
        return indices;
    }
}
