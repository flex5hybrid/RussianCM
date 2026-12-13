using System;
using System.Collections.Generic;
using System.Numerics;
using Robust.Client.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;

namespace Content.Client.CMU14.Replay;

public sealed partial class CMUReplayUIController
{
    [Dependency] private IAudioManager _audio = default!;
    private readonly Queue<CMUReplaySound> _sounds = new();
    private readonly Dictionary<EntityUid, long> _newSounds = new();
    private long _nextSound;
    private bool _soundError;

    internal void SoundStarted(EntityUid uid)
    {
        if (!Active || !InGame || _studio is { IsOpen: true } || !_config.GetCVar(CMUReplayClientCVars.GameAudio) ||
            _audio.BaseGain * _audio.FadeGain <= 0 || _clyde.MainWindow.IsMinimized)
            return;
        if (_newSounds.Count >= 512)
            _newSounds.Clear();
        _newSounds[uid] = _clock.ElapsedMilliseconds;
    }

    private void ObserveSound(long now)
    {
        if (now < _nextSound || !Active || _soundError || _studio is { IsOpen: true } || _clyde.MainWindow.IsMinimized)
            return;
        _nextSound = now + CMUReplaySound.Interval;
        while (_sounds.Count > 0 && _sounds.Peek().Time < now - 301000)
            _sounds.Dequeue();
        if (!_config.GetCVar(CMUReplayClientCVars.GameAudio) || _audio.BaseGain * _audio.FadeGain <= 0)
            return;
        try
        {
            var system = EntityManager.System<AudioSystem>();
            var listener = system.GetListenerCoordinates().Position;
            var model = (Attenuation) _config.GetCVar(Robust.Shared.CVars.AudioAttenuation);
            var query = EntityManager.AllEntityQueryEnumerator<AudioComponent>();
            while (query.MoveNext(out var uid, out var sound))
            {
                if (sound.Deleted || !sound.FileName.StartsWith("/Audio/", StringComparison.Ordinal) ||
                    (!sound.FileName.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) &&
                     !sound.FileName.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) || !sound.Playing)
                    continue;
                var gain = sound.Gain * _audio.FadeGain;
                if (gain <= 0)
                {
                    if (sound.Started)
                        _newSounds.Remove(uid);
                    continue;
                }
                var recent = _newSounds.Remove(uid, out var created);
                if (!sound.Global)
                {
                    var distance = system.GetAudioDistance(Vector2.Distance(listener, sound.Position));
                    var max = sound.MaxDistance;
                    if (distance > max)
                        continue;
                    var near = Math.Max(0.001f, sound.ReferenceDistance);
                    var roll = sound.RolloffFactor;
                    distance = Math.Max(distance, near);
                    gain *= model switch
                    {
                        Attenuation.NoAttenuation => 1,
                        Attenuation.InverseDistance or Attenuation.InverseDistanceClamped =>
                            near / (near + roll * (distance - near)),
                        Attenuation.ExponentDistance or Attenuation.ExponentDistanceClamped =>
                            MathF.Pow(distance / near, -roll),
                        _ => 1 - roll * (distance - near) / Math.Max(0.001f, max - near),
                    };
                    gain *= MathF.Exp(-0.1f * sound.Occlusion);
                }
                var offset = sound.PlaybackPosition;
                var pitch = sound.Pitch;
                if (!float.IsFinite(gain) || gain <= 0 || !float.IsFinite(offset) || offset < 0 ||
                    !float.IsFinite(pitch) || pitch <= 0)
                    continue;
                if (_sounds.Count == CMUReplaySound.MaxPoints)
                    _sounds.Dequeue();
                // A new local source is initially at zero gain until the next audio tick (30 Hz).
                // Anchor a confirmed sound to its actual launch, never backfill a resumed or distant one.
                var lead = recent && sound.Global && now >= created && now - created <= 65 && offset < 0.08f
                    ? (int) (now - created)
                    : 0;
                _sounds.Enqueue(new CMUReplaySound(sound.FileName, uid.Id, now, offset, pitch, Math.Min(1, gain), lead));
            }
        }
        catch (Exception e)
        {
            _soundError = true;
            Log.Warning($"Replay game audio unavailable: {e.Message}");
        }
    }
}
