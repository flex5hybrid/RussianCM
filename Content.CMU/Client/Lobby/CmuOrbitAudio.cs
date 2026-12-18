using Content.Client.Lobby;
using Content.Shared.CCVar;
using Robust.Client.Audio;
using Robust.Client.ResourceManagement;
using Robust.Client.State;
using Robust.Shared.Audio.Sources;
using Robust.Shared.Configuration;
using Robust.Shared.IoC;

namespace Content.Client.CMU14.Lobby;

public sealed partial class CmuOrbitPlot
{
    [Dependency] private IAudioManager _orbitMixer = default!;
    [Dependency] private IResourceCache _orbitResources = default!;
    [Dependency] private IConfigurationManager _orbitConfig = default!;
    [Dependency] private IStateManager _orbitState = default!;

    private IAudioSource? _orbitSource;
    private float _orbitLevel;
    private float _orbitAppliedGain;
    private float _orbitPitch;
    private float _orbitSweep;
    private float _orbitCooldown;

    private float OrbitGain()
    {
        if (!VisibleInTree || !Motion || _orbitState.CurrentState is not LobbyState ||
            _orbitMixer.BaseGain <= 0 || _orbitMixer.FadeGain <= 0 ||
            !_orbitConfig.GetCVar(CCVars.CMULobbyTerminal) ||
            !_orbitConfig.GetCVar(CCVars.CMULobbyKeyTones) ||
            !_orbitConfig.GetCVar(CCVars.LobbyMusicEnabled))
            return 0;

        // OpenAL already applies master gain and the window fade. Use the quieter
        // of the two UI sliders so either one can silence the sweep.
        var ui = _orbitConfig.GetCVar(CCVars.InterfaceVolume);
        var lobby = _orbitConfig.GetCVar(CCVars.LobbyMusicVolume);
        return Math.Clamp(MathF.Min(ui, lobby), 0f, 1f) *
               Math.Clamp(_orbitConfig.GetCVar(CCVars.CMULobbyToneVolume), 0f, 1f);
    }

    private void OrbitCue(int stage)
    {
        if (stage is < 1 or > 5 || _orbitCooldown > 0)
            return;

        var gain = OrbitGain();
        if (!(gain > 0))
            return;

        // Pitch and pitch change per second. A falling pip loses the old fix,
        // a rising sweep leads into the unmodified Blackfoot contact chirp.
        var (path, level, pitch, sweep) = stage switch
        {
            1 => ("/Audio/Machines/quickbeep.ogg",                 0.105f, 0.85f, -2.6f),
            2 => ("/Audio/Effects/double_beep.ogg",              0.090f, 0.83f,  0.0f),
            3 => ("/Audio/CMU14/Blackfoot/radaractive.ogg",       0.075f, 0.94f,  1.1f),
            4 => ("/Audio/CMU14/Blackfoot/radar_new_contact.ogg", 0.135f, 1.00f,  0.0f),
            _ => ("/Audio/Machines/scan_finish.ogg",              0.105f, 1.18f, -1.5f),
        };

        // One local UI source, independent of world sound entities and the music
        // playlist. Drop the cue if all channels are occupied.
        StopOrbitAudio();
        _orbitCooldown = 0.08f;
        if (!_orbitResources.TryGetResource<AudioResource>(path, out var sound) ||
            _orbitMixer.CreateAudioSource(sound) is not { } source)
            return;

        _orbitSource = source;
        _orbitLevel = level;
        _orbitAppliedGain = gain;
        _orbitPitch = pitch;
        _orbitSweep = sweep;
        source.Global = true;
        source.Pitch = pitch;
        source.Gain = level * gain;
        source.StartPlaying();
    }

    private void UpdateOrbitAudio(float seconds)
    {
        if (_orbitCooldown > 0)
            _orbitCooldown -= seconds;
        if (PlayingOrbitSource() is not { } source)
            return;

        var gain = OrbitGain();
        if (!(gain > 0))
        {
            StopOrbitAudio();
            return;
        }

        if (_orbitAppliedGain != gain)
        {
            source.Gain = _orbitLevel * gain;
            _orbitAppliedGain = gain;
        }
        if (_orbitSweep != 0)
        {
            _orbitPitch = Math.Clamp(_orbitPitch + _orbitSweep * seconds, 0.55f, 1.45f);
            source.Pitch = _orbitPitch;
        }
    }

    private IAudioSource? PlayingOrbitSource()
    {
        if (_orbitSource is not { } source)
            return null;

        try
        {
            if (source.Playing)
                return source;
            source.Dispose();
        }
        catch (InvalidOperationException)
        {
            // Rebuilding the audio device can dispose all UI sources mid-sweep.
        }
        _orbitSource = null;
        return null;
    }

    private void StopOrbitAudio()
    {
        PlayingOrbitSource()?.Dispose();
        _orbitSource = null;
        _orbitCooldown = 0;
    }
}
