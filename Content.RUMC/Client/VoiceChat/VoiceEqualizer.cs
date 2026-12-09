using Content.Shared._RuCM.VoiceChat;

namespace Content.Client._RuCM.VoiceChat;

internal readonly record struct VoiceEq(float Bass, float Body, float Mid, float Presence, float Air)
{
    public const int BandCount = 5;

    public static int Frequency(int band) => band switch
    {
        0 => 120,
        1 => 300,
        2 => 1000,
        3 => 2800,
        _ => 6500,
    };

    public float this[int band] => band switch
    {
        0 => Bass,
        1 => Body,
        2 => Mid,
        3 => Presence,
        _ => Air,
    };

    public VoiceEq WithBand(int band, float gain) => band switch
    {
        0 => this with { Bass = gain },
        1 => this with { Body = gain },
        2 => this with { Mid = gain },
        3 => this with { Presence = gain },
        _ => this with { Air = gain },
    };

    public VoiceEq Clamp() => new(Limit(Bass), Limit(Body), Limit(Mid), Limit(Presence), Limit(Air));

    private static float Limit(float gain) => float.IsFinite(gain) ? Math.Clamp(gain, -12f, 12f) : 0;
}

/// <summary>Five independent peaking filters applied before the voice limiter.</summary>
internal sealed class VoiceEqualizer(VoiceEq eq)
{
    private readonly Biquad[] _filters = Build(eq);

    public float Process(float sample)
    {
        for (var i = 0; i < _filters.Length; i++)
            sample = _filters[i].Process(sample);
        return sample;
    }

    public static float[] Analyze(ReadOnlySpan<short> recording)
    {
        var levels = new float[VoiceEq.BandCount];
        for (var band = 0; band < levels.Length; band++)
        {
            var filter = Biquad.Create(VoiceEq.Frequency(band), 0, bandPass: true);
            var power = 0d;
            foreach (var input in recording)
            {
                var sample = filter.Process(input / 32768f);
                power += sample * sample;
            }

            levels[band] = VoiceSignalLevel.MeasureLevelDbfs((float) Math.Sqrt(power / Math.Max(1, recording.Length)));
        }
        return levels;
    }

    private static Biquad[] Build(VoiceEq eq)
    {
        var filters = new List<Biquad>(VoiceEq.BandCount);
        for (var band = 0; band < VoiceEq.BandCount; band++)
        {
            if (eq[band] != 0)
                filters.Add(Biquad.Create(VoiceEq.Frequency(band), eq[band], bandPass: false));
        }
        return filters.ToArray();
    }

    private struct Biquad(float b0, float b1, float b2, float a1, float a2)
    {
        private float _z1;
        private float _z2;

        public static Biquad Create(int frequency, float gain, bool bandPass)
        {
            var angle = MathF.Tau * frequency / VoiceFormat.SampleRate;
            var alpha = MathF.Sin(angle) / (2f * 0.9f);
            var cos = MathF.Cos(angle);
            var amplitude = MathF.Pow(10f, gain / 40f);
            var a0 = 1f + alpha / amplitude;
            return bandPass
                ? new Biquad(alpha / a0, 0, -alpha / a0, -2f * cos / a0, (1f - alpha) / a0)
                : new Biquad((1f + alpha * amplitude) / a0, -2f * cos / a0, (1f - alpha * amplitude) / a0,
                    -2f * cos / a0, (1f - alpha / amplitude) / a0);
        }

        public float Process(float sample)
        {
            var output = b0 * sample + _z1;
            _z1 = b1 * sample - a1 * output + _z2;
            _z2 = b2 * sample - a2 * output;
            return output;
        }
    }
}
