namespace Content.Shared._RuCM.VoiceChat;

/// <summary>RMS excludes DC offset. Peak and clipping are measured before any processing.</summary>
public readonly record struct VoiceSignalLevel(float Rms, float Peak, bool Clipped)
{
    public float RmsDbfs => MeasureLevelDbfs(Rms);
    public float PeakDbfs => MeasureLevelDbfs(Peak);

    public static float MeasureLevelDbfs(float amplitude) => 20f * MathF.Log10(MathF.Max(amplitude, 0.00003162f));

    public static VoiceSignalLevel Measure(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
            return default;

        double sum = 0;
        double squares = 0;
        var peak = 0;
        foreach (var sample in samples)
        {
            sum += sample;
            squares += (double) sample * sample;
            peak = Math.Max(peak, Math.Abs((int) sample));
        }

        var mean = sum / samples.Length;
        var rms = (float) Math.Sqrt(Math.Max(0, squares / samples.Length - mean * mean)) / 32768f;
        return new VoiceSignalLevel(rms, peak / 32768f, peak >= 32760);
    }
}

/// <summary>Measures a short ambient baseline followed by speech above that baseline.</summary>
public struct VoiceMicrophoneCheck
{
    public const int CalibrationFrames = 18;
    public const float AbsoluteFloor = 0.00065f;
    private int _frames;
    private int _speechFrames;
    private float _background;

    public readonly bool Calibrating => _frames < CalibrationFrames;
    public readonly float Background => _background;

    public bool Observe(VoiceSignalLevel level)
    {
        if (Calibrating)
        {
            _background += (level.Rms - _background) / ++_frames;
            return false;
        }

        var threshold = MathF.Max(AbsoluteFloor, _background * 2.1f);
        if (!level.Clipped && level.Rms >= threshold)
            _speechFrames++;
        else if (level.Rms < threshold * 0.6f)
            _background += (level.Rms - _background) * 0.035f;

        return _speechFrames >= 8;
    }
}
