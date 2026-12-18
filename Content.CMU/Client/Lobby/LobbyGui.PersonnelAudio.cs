namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    /// <summary>Share the terminal's mute, volume and debounce with the personnel editor.</summary>
    internal void PlayPersonnelTone(bool confirm = false)
        => PlayOsTone(confirm ? OsTone.Confirm : OsTone.Key);
}
