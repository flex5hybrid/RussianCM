using System;
using Robust.Client.Audio;
using Robust.Shared.Audio.Sources;

namespace Content.Client.CMU14.Replay;

internal sealed partial class CMUReplayWindow
{
    private AudioStream? _audioStream;
    private IAudioSource? _audioSource;
    private bool _audioUnavailable;
    private long _nextSync;

    private void StartAudio()
    {
        if (_clip == null || _clip.Audio.Length == 0 || _audioUnavailable)
            return;
        try
        {
            if (_audioSource == null)
            {
                var manager = IoCManager.Resolve<IAudioManager>();
                _audioStream = manager.LoadAudioRaw(_clip.Audio, 1, CMUReplayClip.AudioRate, "RuCM Replay");
                _audioSource = manager.CreateAudioSource(_audioStream) ?? throw new InvalidOperationException();
                _audioSource.Global = true;
                _audioSource.Gain = 1f;
                _owner.Log.Debug($"Replay audio loaded: {_clip.Audio.Length} samples");
            }
            _audioSource.Pitch = (float) _speeds[_speedIndex];
            _audioSource.PlaybackPosition = (_origin - _clip.Frames[0].At) / 1000f;
            _audioSource.StartPlaying();
            _nextSync = 500;
        }
        catch (Exception e)
        {
            _audioUnavailable = true;
            _owner.Log.Warning($"Replay sound unavailable: {e.Message}");
            DisposeAudio();
        }
    }

    private void SyncAudio()
    {
        if (_audioSource == null || _clip == null || _clock.ElapsedMilliseconds < _nextSync)
            return;
        _nextSync = _clock.ElapsedMilliseconds + 500;
        var target = (_origin - _clip.Frames[0].At + _clock.Elapsed.TotalMilliseconds * _speeds[_speedIndex]) / 1000;
        if (target < _clip.Duration / 1000d && Math.Abs(target - _audioSource.PlaybackPosition) > 0.06)
            _audioSource.PlaybackPosition = (float) target;
    }

    private void DisposeAudio()
    {
        _audioSource?.Dispose();
        _audioSource = null;
        _audioStream?.Dispose();
        _audioStream = null;
    }
}
