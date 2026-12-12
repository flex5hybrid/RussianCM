using Content.Shared._RuCM.VoiceChat;

namespace Content.Client._RuCM.VoiceChat;

internal static class VoiceSampleSpectrum
{
    /// <summary>Band-pass RMS of the recorded dry sample, using octave-width filters.</summary>
    public static float[] Analyze(ReadOnlySpan<short> samples)
    {
        var result = new float[VoiceEq.Count];
        const int window = 4096;
        const int maxWindows = 16;
        var windows = Math.Clamp(samples.Length / window, 1, maxWindows);
        var count = Math.Min(window, samples.Length);

        for (var band = 0; band < result.Length; band++)
        {
            var frequency = VoiceEq.Frequencies[band];
            var omega = Math.Tau * frequency / VoiceFormat.SampleRate;
            var alpha = Math.Sin(omega) / (2 * 1.15);
            var b0 = alpha / (1 + alpha);
            var a1 = -2 * Math.Cos(omega) / (1 + alpha);
            var a2 = (1 - alpha) / (1 + alpha);
            var energy = 0d;

            for (var w = 0; w < windows; w++)
            {
                var offset = windows == 1 ? 0 : (int) ((long) (samples.Length - count) * w / (windows - 1));
                var z1 = 0d;
                var z2 = 0d;
                foreach (var value in samples.Slice(offset, count))
                {
                    var input = value / 32768d;
                    var output = b0 * input + z1;
                    z1 = -a1 * output + z2;
                    z2 = -b0 * input - a2 * output;
                    energy += output * output;
                }
            }

            var rms = Math.Sqrt(energy / Math.Max(1, windows * count));
            result[band] = (float) (20 * Math.Log10(Math.Max(0.00001, rms)));
        }
        return result;
    }
}
