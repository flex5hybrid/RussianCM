using System.Threading;
using System.Threading.Tasks;
using Content.Shared._RuCM.VoiceChat;
using Robust.Shared.Log;

namespace Content.Client._RuCM.VoiceChat;

/// <summary>Applies the selected effects off the game thread and plays the result locally.</summary>
internal sealed class VoiceSamplePlayback : IDisposable
{
    private readonly IVoicePlayback _playback;
    private readonly CancellationTokenSource _cancel = new();
    private readonly Task<short[]> _rendered;
    private int _position;

    public VoiceSamplePlayback(IVoicePlayback playback, short[] recording, VoiceInputProcessor process)
    {
        _playback = playback;
        var token = _cancel.Token;
        _rendered = Task.Run(() => Render(recording, process, token), token);
    }

    public bool Update(float volume)
    {
        if (!_rendered.IsCompleted)
            return true;

        short[] pcm;
        try
        {
            pcm = _rendered.GetAwaiter().GetResult();
        }
        catch (Exception exception)
        {
            Logger.GetSawmill("rucm.voice").Error($"Failed to process voice sample: {exception}");
            return false;
        }

        var queued = _playback.QueuedFrames;
        while (queued < VoiceFormat.PlaybackBufferFrames && _position < pcm.Length)
        {
            _playback.Queue(pcm.AsSpan(_position, VoiceFormat.FrameSamples));
            _position += VoiceFormat.FrameSamples;
            queued++;
        }

        if (queued == 0)
            return false;

        _playback.Play(0, volume);
        return true;
    }

    private static short[] Render(short[] recording, VoiceInputProcessor process, CancellationToken token)
    {
        var pcm = (short[]) recording.Clone();
        for (var position = 0; position < pcm.Length; position += VoiceFormat.FrameSamples)
        {
            token.ThrowIfCancellationRequested();
            var frame = pcm.AsSpan(position, VoiceFormat.FrameSamples);
            process(frame, VoiceSignalLevel.Measure(frame));
        }
        return pcm;
    }

    public void Dispose()
    {
        _cancel.Cancel();
        _cancel.Dispose();
        _playback.Dispose();
    }
}
