using Content.Shared._RuCM.VoiceChat;

namespace Content.Client._RuCM.VoiceChat;

/// <summary>Original, locally synthesized switch contact and squelch.</summary>
internal static class RadioSound
{
    private static readonly short[] Open = Render(true);
    private static readonly short[] Close = Render(false);
    public static ReadOnlySpan<short> Key(bool down) => down ? Open : Close;

    private static short[] Render(bool down)
    {
        var result = new short[VoiceFormat.FrameSamples * (down ? 4 : 6)];
        var noise = new Random(down ? 42 : 71);
        var low = 0f;
        var bass = 0f;
        for (var i = 0; i < result.Length; i++)
        {
            var t = (float) i / VoiceFormat.SampleRate;
            low += 0.43f * (noise.NextSingle() * 2 - 1 - low);
            bass += 0.095f * (low - bass);
            var hiss = (low - bass) * MathF.Exp(-t * (down ? 56 : 31));
            var click = MathF.Sin(MathF.Tau * 680 * t) * MathF.Exp(-t * 290);
            var chirp = down && t is > 0.013f and < 0.063f
                ? MathF.Sin(MathF.Tau * 1180 * t) * MathF.Sin(MathF.PI * (t - 0.013f) / 0.05f) : 0f;
            result[i] = (short) (click * 8200 + hiss * 10500 + chirp * 2700);
        }
        return result;
    }
}
