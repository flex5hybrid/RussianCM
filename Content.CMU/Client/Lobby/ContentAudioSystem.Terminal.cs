using Content.Client.Lobby;
using Content.Shared.CCVar;

namespace Content.Client.Audio;

public sealed partial class ContentAudioSystem
{
    public bool CanStepLobbyTrack =>
        _state.CurrentState is LobbyState && _lobbySoundtrackInfo != null && _lobbyPlaylist is { Length: > 1 };

    /// <summary>Use only the active server playlist. A stopped stream must stay stopped.</summary>
    public void StepLobbyTrack(int direction)
    {
        if (!CanStepLobbyTrack || _lobbyPlaylist is not { } tracks || _lobbySoundtrackInfo == null ||
            !_configManager.GetCVar(CCVars.LobbyMusicEnabled))
            return;

        var current = Array.IndexOf(tracks, _lobbySoundtrackInfo.Filename);
        if (current < 0)
            return;

        var next = (current + Math.Sign(direction) + tracks.Length) % tracks.Length;
        EndLobbyMusic();
        PlaySoundtrack(tracks[next]);
    }
}
