namespace Content.Client._RuCM.VoiceChat;

internal enum VoicePresetId
{
    Natural,
    Veteran,
    Low,
    Clear,
    Yautja,
    Xeno,
}

internal readonly record struct VoicePreset(float Pitch, float Formants, float Texture, float Gain, VoiceEq Eq = default)
{
    public static VoicePreset Default(VoicePresetId id) => id switch
    {
        VoicePresetId.Veteran => new(-2.8f, -2f, 0.06f, 1f),
        VoicePresetId.Low => new(-5f, -2.5f, 0.11f, 0f),
        VoicePresetId.Clear => new(2f, 1.4f, 0f, 0f),
        VoicePresetId.Yautja => new(-4f, -3f, 0.45f, 1f),
        VoicePresetId.Xeno => new(2f, -3f, 0.68f, 2f),
        _ => default,
    };

    public VoicePreset Clamp() => new(
        Limit(Pitch, -7, 5),
        Limit(Formants, -4, 4),
        Limit(Texture, 0, 0.85f),
        Limit(Gain, -12, 12),
        Eq.Clamp());

    private static float Limit(float value, float min, float max) =>
        float.IsFinite(value) ? Math.Clamp(value, min, max) : 0f;
}
