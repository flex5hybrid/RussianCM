using System.Linq;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private void RevealFile()
    {
        CharacterSetupState.Children.OfType<CharacterSetupGui>().FirstOrDefault()?.ProfileEditor.ScanPortrait();
    }

    /// <summary>Route desktop shortcuts through the same setup screen as the character preview.</summary>
    public void OpenDossier(bool loadout)
    {
        if (!VisibleInTree)
            return;

        // Returning from chat must keep the current draft. Opening setup again would reload it.
        if (EditorHeader.Visible && !CharacterSetupState.Visible)
            ShowEditorChat(false);
        else if (!CharacterSetupState.Visible)
        {
            if (CharacterPreview.CharacterSetupButton.Disabled)
                return;

            OpenPersonnel?.Invoke();
        }

        if (!CharacterSetupState.VisibleInTree ||
            CharacterSetupState.Children.OfType<CharacterSetupGui>().FirstOrDefault() is not { } setup ||
            !setup.ProfileEditor.VisibleInTree)
            return;

        if (loadout)
            setup.ProfileEditor.OpenGlobalLoadout();
        else
            setup.ProfileEditor.SelectAssignmentTab(_ticker?.CurrentGamemodeTitle);
    }
}
