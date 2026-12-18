using Robust.Shared.Audio.Components;

namespace Content.Shared._RMC14.Cassette;

// CMU14: autoplay hooks into the cassette player's private playback helpers.
public abstract partial class SharedCassetteSystem
{
    /// <summary>
    ///     True when the player thinks it is playing a tape song but that song's audio has finished and despawned.
    ///     Custom tracks are played on the client only and never count.
    /// </summary>
    public bool CMUHasSongEnded(Entity<CassettePlayerComponent> player)
    {
        return player.Comp.State == AudioState.Playing &&
               player.Comp.AudioStream is { } stream &&
               TerminatingOrDeleted(stream) &&
               GetTape(player) is { Comp.Custom: false };
    }

    /// <summary>
    ///     Plays the song after the current one for <paramref name="listener"/>, wrapping to the first song after the last.
    /// </summary>
    public void CMUPlayNextSong(Entity<CassettePlayerComponent> player, EntityUid listener)
    {
        PlaySong(player, listener, player.Comp.Tape + 1);
        var msg = Loc.GetString("rmc-cassette-playing",
            ("player", player),
            ("current", GetCurrentSongCount(player)),
            ("total", GetTotalSongs(player)));
        _popup.PopupEntity(msg, player, listener);
    }
}
