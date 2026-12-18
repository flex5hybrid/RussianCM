using Content.Client.CMU14.Lobby;
using Content.Client.Stylesheets;
using Robust.Client.ResourceManagement;
using Robust.Shared.IoC;

namespace Content.Client.Lobby.UI;

public sealed partial class LobbyGui
{
    private CmuLobbyDialogTheme? _dialogTheme;
    private bool _dialogsBound;

    private void BindDialogTheme()
    {
        _dialogsBound = true;
        _stylesheetManager.ChatFontChanged += UpdateDialogTheme;
        UpdateDialogTheme();
    }

    private void UpdateDialogTheme()
    {
        if (!_dialogsBound)
            return;

        if (!_terminal || !StyleNano.CrtUiEnabled)
        {
            ReleaseDialogTheme();
            return;
        }

        // SetUpLobbyCrt also runs when only the signal strength has changed.
        // Reuse the two sheets until Nano actually changes font or palette.
        var nano = _stylesheetManager.SheetNano;
        if (_dialogTheme == null)
        {
            _dialogTheme = new CmuLobbyDialogTheme(
                IoCManager.Resolve<IResourceCache>(), _stylesheetManager, UserInterfaceManager,
                VoteContainer, CharacterSetupState);
        }
        _dialogTheme.Refresh(nano);
        Stylesheet = _dialogTheme.Content;
    }

    private void ReleaseDialogTheme()
    {
        if (_dialogTheme == null)
            return;

        if (ReferenceEquals(Stylesheet, _dialogTheme.Content))
            Stylesheet = _stylesheetManager.SheetNano;
        _dialogTheme.Dispose();
        _dialogTheme = null;
    }

    private void UnbindDialogTheme()
    {
        _dialogsBound = false;
        _stylesheetManager.ChatFontChanged -= UpdateDialogTheme;
        ReleaseDialogTheme();
    }
}
