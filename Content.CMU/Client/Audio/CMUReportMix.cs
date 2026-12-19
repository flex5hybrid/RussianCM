using Content.Shared.CMU14.Audio;

namespace Content.Client.CMU14.Audio;

/// <summary>The direct shot is predicted separately. A nearby report contributes only its reflections.</summary>
internal readonly record struct CMUReportMix(string? Body, float Gain, string Echo, float EchoGain, float Pitch)
{
    internal static float Delay(float distance) => MathF.Min(0.65f, distance / 300f);

    internal static CMUReportMix Calculate(CMUReportKind kind, float distance, float near, float range,
        bool sourceInside, bool listenerInside, bool acrossFloors, float obstruction, string? zone,
        int levels = 1, int barriers = 1)
    {
        if (distance > range || near >= range)
            return default;

        var blast = kind is CMUReportKind.Blast or CMUReportKind.Shell;
        var weight = kind switch
        {
            CMUReportKind.Light => 0.68f,
            CMUReportKind.Heavy => 1.12f,
            CMUReportKind.Blast => 1.17f,
            CMUReportKind.Shell => 1.42f,
            _ => 1f,
        };
        var pitch = kind switch
        {
            CMUReportKind.Light => 1.14f,
            CMUReportKind.Heavy or CMUReportKind.Shell => 0.86f,
            _ => 1f,
        };

        var echo = zone switch
        {
            "karst" => "cave",
            _ when listenerInside => "room",
            "leaves" => "woods",
            "traffic" => "street",
            _ => "field",
        };

        var reflection = echo switch
        {
            "cave" => 0.255f,
            "room" => 0.235f,
            "street" => 0.18f,
            "woods" => 0.075f,
            _ => 0.105f,
        };

        var sealedPath = acrossFloors && barriers > 0;
        var blocked = sealedPath || sourceInside != listenerInside || obstruction >= 0.75f;
        var transmission = sourceInside != listenerInside || obstruction >= 0.75f ? .61f : 1f;
        if (acrossFloors)
        {
            // An open staircase preserves highs. Concrete passes mostly the lower
            // frequencies, and each additional floor further reduces the report.
            transmission *= MathF.Pow(.74f, levels) * MathF.Pow(blast ? .63f : .50f, barriers);
            pitch *= MathF.Pow(.963f, levels) * MathF.Pow(.93f, barriers);
        }
        var echoGain = reflection * weight * transmission / (1f + distance / 12f);
        if (distance < near || acrossFloors && near > 0 && distance == near)
            return new(null, 0, echo, echoGain, pitch);

        var path = acrossFloors ? MathF.Sqrt(distance * distance + 12.25f * levels * levels) : distance;
        var progress = Math.Clamp((path - near) / (range - near), 0f, 1f);
        var distant = distance >= 33 || progress >= 0.55f;
        var gain = 0.49f * weight * transmission * (0.19f + 0.81f * MathF.Pow(1 - progress, 1.65f));
        pitch *= 1 - 0.16f * progress;
        // Keep the local colour even where the optional reflection voice fades away.
        gain *= echo switch
        {
            "woods" => 1 - 0.28f * progress,
            "street" => 1 + 0.14f * progress,
            "cave" => 1 + 0.09f * progress,
            _ => 1f,
        };
        pitch *= echo switch
        {
            "woods" => 1 - 0.09f * progress,
            "cave" => 1 - 0.15f * progress,
            "room" => 1 - 0.07f * progress,
            _ => 1f,
        };

        // Beyond the first reflections the rolling tail is baked into the mono recording.
        if (blocked)
            return new(blast ? "buried" : "thump", gain, echo, distant ? 0 : echoGain, pitch);
        if (distant)
            return new(blast ? "thunder" : "roll", gain, echo, 0, pitch);

        var body = kind switch
        {
            CMUReportKind.Light => "light",
            CMUReportKind.Heavy => "heavy",
            CMUReportKind.Blast => "blast",
            CMUReportKind.Shell => "shell",
            _ => "rifle",
        };
        return new(body, gain, echo, echoGain, pitch);
    }
}
