namespace Content.Client.CMU14.Audio;

internal static class CMUAmbienceMix
{
    // Linear gain after the ambience slider. Keep headroom for speech and combat.
    internal const float Master = .32f;

    internal static float Trim(string layer) => layer switch
    {
        "wind" or "breakers" => .36f,
        "dunes" or "rapids" or "whiteout" or "spillway" => .52f,
        "woodland" or "crickets" or "canopy" => .76f,
        _ => 1f,
    };

    internal static float Approach(float current, float target, float dt, bool isolate = false)
    {
        var decay = target >= current ? 1.9f : isolate ? 16f : 4.6f;
        var value = target + (current - target) * MathF.Exp(-decay * Math.Max(0, dt));
        return target <= 0 && value < .00025f ? 0 : value;
    }
}
