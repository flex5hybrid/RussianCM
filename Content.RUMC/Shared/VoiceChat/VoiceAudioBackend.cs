namespace Content.Shared._RuCM.VoiceChat;

/// <summary>The native audio capability supplied by the installed RuCM client executable.</summary>
public interface IVoiceAudioBackend
{
    IReadOnlyList<string> GetCaptureDevices();
    IVoiceInput OpenInput(string device);
    IVoicePlayback? OpenPlayback();
    IVoiceEncoder CreateEncoder();
    IVoiceDecoder CreateDecoder();
}

public interface IVoiceCapture : IDisposable
{
    int SamplesAvailable { get; }
    void Read(short[] frame);
}

public enum VoiceInputMode
{
    Idle,
    Transmit,
    Check,
    MonitorRaw,
    MonitorProcessed,
    RecordSample,
}

public delegate void VoiceInputProcessor(Span<short> pcm, VoiceSignalLevel input);

public readonly record struct VoiceInputFrame(ushort Sequence, byte[]? Packet, short[]? Pcm);

public readonly record struct VoiceInputDiagnostics(
    bool Ready,
    bool Failed,
    VoiceSignalLevel Input,
    VoiceSignalLevel Output,
    int BufferedFrames,
    long Overflows,
    long DroppedFrames,
    double ProcessingMilliseconds,
    double PeakProcessingMilliseconds,
    double QueueMilliseconds,
    int RecordedSamples);

/// <summary>The installed audio worker owns the capture device and the encoder.</summary>
public interface IVoiceInput : IDisposable
{
    const int SampleLengthSeconds = 15;
    const int MaxRecordedSamples = SampleLengthSeconds * VoiceFormat.SampleRate;

    void SetMode(VoiceInputMode mode, VoiceInputProcessor? processor = null);
    /// <summary>Stops local recording and returns the captured PCM as complete frames.</summary>
    short[] StopRecording();
    bool TryRead(out VoiceInputFrame frame);
    VoiceInputDiagnostics Diagnostics { get; }
}

public interface IVoicePlayback : IDisposable
{
    int QueuedFrames { get; }
    void Queue(ReadOnlySpan<short> pcm);
    void Play(float pan, float volume);
}

public interface IVoiceEncoder : IDisposable
{
    byte[] Encode(ReadOnlySpan<short> pcm);
    void Reset();
}

public interface IVoiceDecoder : IDisposable
{
    bool Decode(ReadOnlySpan<byte> packet, Span<short> pcm, bool recoverPrevious);
    void Reset();
}

public static class VoiceAudioBackend
{
    // Set only by the locally installed game entry point. Downloaded content ships no native bridge.
    public static IVoiceAudioBackend? Current { get; set; }
}
