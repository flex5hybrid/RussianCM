using Content.Shared.CMU14.Casino;

namespace Content.Client.CMU14.Casino;

internal static class CMUSlotReels
{
    private static readonly float[] Stops = [0.20f, 0.31f, 0.44f, 0.56f, CMUSlotMachineComponent.RevealFraction];

    public static float Stop(int reel) => Stops[reel];

    public static float Progress(TimeSpan end, TimeSpan now, float duration) =>
        duration > 0 ? Math.Clamp(1 - (float) (end - now).TotalSeconds / duration, 0, 1) : 1;

    public static float Offset(float untilStop, bool finalReel)
    {
        // Roll at full speed, brake smoothly and overshoot a fraction of a symbol before settling.
        if (untilStop <= 0)
        {
            var t = Math.Min(-untilStop / 0.14f, 1);
            return -0.27f * MathF.Sin(MathF.PI * t) * (1 - t);
        }

        const float speed = 20;
        var brakingTime = finalReel ? 0.92f : 0.30f;
        return untilStop >= brakingTime
            ? speed * (untilStop - brakingTime / 2)
            : speed * untilStop * untilStop / (2 * brakingTime);
    }
}
