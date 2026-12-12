namespace Content.Client._RuCM.VoiceChat;

internal enum VoicePresetId
{
    Natural,
    Veteran,
    Low,
    Clear,
    Yautja,
    Xeno,
    Recruit,
    Medic,
    Commander,
    Scout,
    Synthetic,
    Survivor,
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
        VoicePresetId.Recruit => new(3.2f, 2.2f, 0.02f, -1f),
        VoicePresetId.Medic => new(0.7f, 1.1f, 0f, 1f),
        VoicePresetId.Commander => new(-1.9f, -1.2f, 0.12f, 2f),
        VoicePresetId.Scout => new(-0.6f, 1.8f, 0.04f, -1f),
        VoicePresetId.Synthetic => new(0.5f, -2.6f, 0.31f, 0f),
        VoicePresetId.Survivor => new(-3.4f, 0.8f, 0.24f, 1f),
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
