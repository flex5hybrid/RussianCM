using Content.Shared._RuCM.VoiceChat;

namespace Content.Client._RuCM.VoiceChat;

internal readonly record struct VoiceEq(float Bass, float Body, float LowMid, float Mid, float Presence, float Air)
{
    public const float LimitDb = 6f;
    public const int Count = 6;
    public static readonly int[] Frequencies = new int[Count] { 120, 250, 500, 1000, 2500, 5000 };

    public float this[int band] => band switch
    {
        0 => Bass,
        1 => Body,
        2 => LowMid,
        3 => Mid,
        4 => Presence,
        5 => Air,
        _ => throw new ArgumentOutOfRangeException(nameof(band)),
    };

    public VoiceEq WithBand(int band, float gain) => band switch
    {
        0 => this with { Bass = gain },
        1 => this with { Body = gain },
        2 => this with { LowMid = gain },
        3 => this with { Mid = gain },
        4 => this with { Presence = gain },
        5 => this with { Air = gain },
        _ => throw new ArgumentOutOfRangeException(nameof(band)),
    };

    // Reserve headroom for overlapping boosts. Cuts and a flat curve stay at unity.
    public float HeadroomDb()
    {
        var peak = 0f;
        for (var i = 0; i < Count; i++)
            peak = MathF.Max(peak, VoiceEqualizer.ResponseDb(this, Frequencies[i]));
        return Math.Clamp(peak, 0, 12);
    }

    public VoiceEq Clamp() => new(ClampBand(Bass), ClampBand(Body), ClampBand(LowMid),
        ClampBand(Mid), ClampBand(Presence), ClampBand(Air));

    private static float ClampBand(float gain) => float.IsFinite(gain) ? Math.Clamp(gain, -LimitDb, LimitDb) : 0;
}

internal sealed class VoiceEqualizer
{
    private readonly Band[] _bands = new Band[VoiceEq.Count];
    private VoiceEq _settings;

    public void Configure(VoiceEq settings)
    {
        if (_settings == settings)
            return;

        for (var i = 0; i < _bands.Length; i++)
        {
            if (_settings[i] != settings[i])
                _bands[i] = new Band(VoiceEq.Frequencies[i], settings[i]);
        }
        _settings = settings;
    }

    public float Process(float sample)
    {
        if (_settings == default)
            return sample;

        foreach (ref var band in _bands.AsSpan())
            sample = band.Process(sample);
        return sample;
    }

    public static float ResponseDb(VoiceEq settings, float frequency)
    {
        var sum = 0f;
        for (var i = 0; i < VoiceEq.Count; i++)
            sum += new Band(VoiceEq.Frequencies[i], settings[i]).ResponseDb(frequency);
        return sum;
    }

    private struct Band
    {
        private readonly bool _enabled;
        private readonly float _b0, _b1, _b2, _a1, _a2;
        private float _z1, _z2;

        public Band(float frequency, float gain)
        {
            if (gain == 0)
                return;

            _enabled = true;
            var amplitude = MathF.Pow(10f, gain / 40f);
            var radians = MathF.Tau * frequency / VoiceFormat.SampleRate;
            const float q = 1.15f;
            var alpha = MathF.Sin(radians) / (2f * q);
            var a0 = 1f + alpha / amplitude;
            _b0 = (1f + alpha * amplitude) / a0;
            _b1 = _a1 = -2f * MathF.Cos(radians) / a0;
            _b2 = (1f - alpha * amplitude) / a0;
            _a2 = (1f - alpha / amplitude) / a0;
        }

        public float Process(float sample)
        {
            if (!_enabled)
                return sample;

            var output = _b0 * sample + _z1;
            _z1 = _b1 * sample - _a1 * output + _z2;
            _z2 = _b2 * sample - _a2 * output;
            return output;
        }

        public float ResponseDb(float frequency)
        {
            if (!_enabled)
                return 0;

            var radians = Math.PI * 2 * frequency / VoiceFormat.SampleRate;
            var (sin, cos) = Math.SinCos(radians);
            var (sin2, cos2) = Math.SinCos(radians * 2);
            var numerator = MagnitudeSquared(_b0 + _b1 * cos + _b2 * cos2, _b1 * sin + _b2 * sin2);
            var denominator = MagnitudeSquared(1 + _a1 * cos + _a2 * cos2, _a1 * sin + _a2 * sin2);
            return (float) (10 * Math.Log10(numerator / denominator));
        }

        private static double MagnitudeSquared(double real, double imaginary) => real * real + imaginary * imaginary;
    }
}
