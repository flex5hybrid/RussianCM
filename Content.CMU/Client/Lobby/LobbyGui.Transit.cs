using Content.Shared.Preferences;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private void BeginTransit()
    {
        // Preferences can arrive after the lobby screen. The boot never waits for them.
        DesktopBoot.Begin(IoCManager.Resolve<IClientPreferencesManager>());
    }

    internal static string? TransitIdentity(PlayerPreferences? preferences)
    {
        if (preferences == null || preferences.SelectedCharacterIndex < 0 ||
            !preferences.Characters.TryGetValue(preferences.SelectedCharacterIndex, out var profile)
            || string.IsNullOrWhiteSpace(profile.Name))
            return null;

        var name = profile.Name.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return Loc.GetString("cmu-transit-personnel",
            ("slot", (preferences.SelectedCharacterIndex + 1).ToString("D4")), ("name", name));
    }
}
