namespace Content.Shared._RuCM.VoiceChat;

/// <summary>The native audio capability supplied by the installed RuCM client executable.</summary>
public interface IVoiceAudioBackend
{
    IReadOnlyList<string> GetCaptureDevices();
    IVoiceCapture? OpenCapture(string device);
    IVoicePlayback? OpenPlayback();
    IVoiceEncoder CreateEncoder();
    IVoiceDecoder CreateDecoder();
}

public interface IVoiceCapture : IDisposable
{
    int SamplesAvailable { get; }
    void Read(short[] frame);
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
