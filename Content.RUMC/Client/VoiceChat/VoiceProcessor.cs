using System.Numerics;
using Content.Shared._RuCM.VoiceChat;

namespace Content.Client._RuCM.VoiceChat;

internal readonly record struct VoiceInputSettings(float GainDb, bool Agc, bool SuppressNoise);

/// <summary>Streaming voice processing at 48 kHz with fixed-duration output.</summary>
internal sealed class VoiceProcessor
{
    private readonly VoicePitchShifter _shifter = new();
    private VoiceEq _lastEq;
    private float _headroom;
    private readonly VoiceEqualizer _equalizer = new();
    private float _lastInput;
    private float _highPass;
    private float _noiseFloor = 0.001f;
    private float _agc = 1f;
    private float _suppression = 1f;
    private float _body;
    private float _cycle;
    private float _gain = 1;

    public void Process(Span<short> pcm, VoicePreset preset, VoicePresetId profile)
    {
        Process(pcm, preset, profile, default, VoiceSignalLevel.Measure(pcm));
    }

    public void Process(Span<short> pcm, VoicePreset preset, VoicePresetId profile,
        VoiceInputSettings settings, VoiceSignalLevel input)
    {
        var pitch = MathF.Pow(2f, preset.Pitch / 12f);
        var formants = MathF.Pow(2f, preset.Formants / 12f);
        var manualGain = MathF.Pow(10f, settings.GainDb / 20f);
        if (_lastEq != preset.Eq)
        {
            _lastEq = preset.Eq;
            _headroom = _lastEq.HeadroomDb();
        }
        var presetGain = MathF.Pow(10f, (preset.Gain - _headroom) / 20f);
        var spectralShift = preset.Pitch != 0 || preset.Formants != 0;
        var modulationHz = profile == VoicePresetId.Xeno ? 71f : 39f;
        _equalizer.Configure(preset.Eq);

        // Follow soft background quickly downward and slowly upward. Freeze the
        // estimate on strong onsets so the expander does not classify speech as noise.
        if (input.Rms < _noiseFloor * 2f)
            _noiseFloor += (input.Rms - _noiseFloor) * (input.Rms < _noiseFloor ? 0.12f : 0.012f);
        var voiceFloor = MathF.Max(0.0005f, _noiseFloor * 1.35f);
        var targetSuppression = settings.SuppressNoise
            ? Math.Clamp(input.Rms / voiceFloor - 0.4f, 0.18f, 1f)
            : 1f;
        var targetAgc = settings.Agc && input.Rms > voiceFloor
            ? Math.Clamp(0.115f / (input.Rms * manualGain), 0.24f, 16f)
            : 1f;
        var agcRate = targetAgc < _agc ? 0.0028f : 0.00055f;

        for (var i = 0; i < pcm.Length; i++)
        {
            var sample = pcm[i] / 32768f;
            _highPass = 0.9902f * (_highPass + sample - _lastInput);
            _lastInput = sample;
            _suppression += (targetSuppression - _suppression) * (targetSuppression > _suppression ? 0.018f : 0.0016f);
            _agc += (targetAgc - _agc) * agcRate;
            sample = _highPass * _suppression * MathF.Min(32f, manualGain * _agc);

            if (spectralShift)
                sample = _shifter.Process(sample, pitch, formants);

            if (preset.Texture > 0f)
            {
                _body += (sample - _body) * 0.10f;
                _cycle += modulationHz * MathF.Tau / VoiceFormat.SampleRate;
                if (_cycle > MathF.Tau)
                    _cycle -= MathF.Tau;
                var grit = MathF.Sin(_cycle) * (0.7f * sample + 0.3f * _body);
                var depth = profile is VoicePresetId.Xeno or VoicePresetId.Yautja
                    ? preset.Texture : preset.Texture * 0.22f;
                sample = sample * (1f - 0.32f * depth) + grit * depth;
            }

            sample = _equalizer.Process(sample) * presetGain;
            const float ceiling = 0.89f;
            var targetLimiter = ceiling / MathF.Max(ceiling, MathF.Abs(sample));
            // Instantaneous attack catches the first peak; release avoids pumping between samples.
            _gain = targetLimiter < _gain ? targetLimiter : MathF.Min(targetLimiter, _gain + 0.00027f);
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
    private readonly int[] _peak = new int[Bins];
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

        // Keep the relative phases of bins belonging to one harmonic. Advancing
        // them independently smears transients and produces a metallic chorus.
        for (var bin = 0; bin < Bins; bin++)
        {
            var peak = bin;
            for (var nearby = Math.Max(1, bin - 2); nearby <= Math.Min(Bins - 2, bin + 2); nearby++)
            {
                if (_magnitude[nearby] > _magnitude[peak])
                    peak = nearby;
            }
            _peak[bin] = peak;
            _outputPhase[bin] = !_primed || pitch == 1f
                ? _previousPhase[bin]
                : Math.IEEERemainder(_outputPhase[bin] + _frequencies[bin] * pitch, Math.Tau);
        }

        Array.Clear(_spectrum);
        for (var bin = 1; bin < Bins - 1; bin++)
        {
            var origin = bin / pitch;
            if (origin >= Bins - 1)
                break;

            var source = (int) MathF.Round(origin);
            var peak = _peak[source];
            var phase = _outputPhase[peak] + (_previousPhase[source] - _previousPhase[peak]);
            var desiredEnvelope = Interpolate(_envelope, bin / formants);
            var originalEnvelope = Interpolate(_envelope, origin);
            var magnitude = Interpolate(_magnitude, origin) * Math.Exp(Math.Clamp(desiredEnvelope - originalEnvelope, -0.85, 0.85));
            _spectrum[bin] = Complex.FromPolarCoordinates(magnitude, phase);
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
