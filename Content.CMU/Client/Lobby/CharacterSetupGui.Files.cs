using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Interface;
using Content.Shared.CCVar;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client.Lobby.UI;

public sealed partial class CharacterSetupGui
{
    internal event Action? CreateRequested;
    internal event Action? SaveRequested;
    internal event Action? ResetRequested;

    private bool _compact;
    private bool _sent;

    private void InitializeFiles()
    {
        ApplyFileRail();
        ProfileEditor.DraftChanged += SyncDraft;
        SaveDraftButton.OnPressed += _ => SaveRequested?.Invoke();
        ResetDraftButton.OnPressed += _ => ResetRequested?.Invoke();
        CreateCharacterButton.OnPressed += _ => CreateRequested?.Invoke();
        FileSearch.OnTextChanged += _ =>
        {
            FilterFiles();
            CharacterSidebar.SetScrollValue(Vector2.Zero);
        };
        FileToggle.OnPressed += _ => ToggleRail(ServiceToggle);
        ServiceToggle.OnPressed += _ => ToggleRail(FileToggle);
    }

    private void ToggleRail(Button other)
    {
        other.Pressed = false;
        ApplyFileRail();
        (UserInterfaceManager.ActiveScreen as LobbyGui)?.PlayPersonnelTone();
    }

    private void FitEditorHeader()
    {
        if (Width <= 0)
            return;

        var compact = Width < 1190;
        if (_compact != compact)
        {
            _compact = compact;
            FileToggle.Pressed = !compact;
            ServiceToggle.Pressed = false;
        }
        ApplyFileRail();
        EditorTitle.Visible = Width >= 1050;
    }

    private void ApplyFileRail()
    {
        const int gap = 4;
        var width = Width < 1350 ? 196 : 230;
        FileRail.SetWidth = width;
        FileHeading.Text = Loc.GetString(width < 210 ? "cmu-files-short-header" : "cmu-files-header");
        FileListPanel.Visible = FileToggle.Pressed;
        ServiceRail.Visible = ServiceToggle.Pressed;
        FileRail.Visible = FileToggle.Pressed || ServiceToggle.Pressed;
        // Reserve the rail before the first layout. Reparenting the editor releases its previews.
        CharEditor.Margin = new Thickness(FileRail.Visible ? width + gap : 0, 0, 0, 0);
        if (!FileListPanel.Visible)
        {
            foreach (var card in Characters.Children.OfType<CharacterPickerButton>())
                card.ConfirmDeletion(false);
        }
    }

    internal void FileOpened(bool created = false)
    {
        _sent = false;
        SyncDraft();
        if (created)
            FileSearch.SetText(string.Empty, true);
        if (!_compact)
            return;

        FileToggle.Pressed = ServiceToggle.Pressed = false;
        ApplyFileRail();
    }

    private void FilterFiles()
    {
        var query = FileSearch.Text.Trim();
        var any = false;
        foreach (var card in Characters.Children.OfType<CharacterPickerButton>())
        {
            card.Visible = card.CharacterName.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            any |= card.Visible;
            if (!card.Visible)
                card.ConfirmDeletion(false);
        }
        FileEmpty.Visible = !any && query.Length > 0;
    }

    internal void MarkSent()
    {
        _sent = true;
        SyncDraft();
        if (_sent && UserInterfaceManager.ActiveScreen is LobbyGui lobby)
            DraftCue.Reveal(lobby.PersonnelScanStrength, receipt: true);
    }

    private void SyncDraft()
    {
        var dirty = ProfileEditor.IsDirty;
        var loaded = ProfileEditor.Profile != null && _preferencesManager.ServerDataLoaded;
        var limit = _cfg.GetCVar(CCVars.GameMaxCharacterSlots);
        var unlocked = ProfileEditor.CharacterSlot is { } slot && CmuPersonnelFiles.InRange(slot, limit);
        if (dirty || !loaded)
            _sent = false;

        SaveDraftButton.Disabled = !loaded || !unlocked || !ProfileEditor.CanSaveDraft;
        ResetDraftButton.Disabled = !loaded || !dirty;
        EditorTitle.Text = ProfileEditor.Profile?.Name ?? string.Empty;
        EditorTitle.ToolTip = EditorTitle.Text;
        var status = !loaded ? "cmu-files-loading"
            : !unlocked ? "cmu-files-locked"
            : dirty ? ProfileEditor.CanSaveDraft ? "cmu-files-dirty" : "cmu-files-invalid"
            : _sent ? "cmu-files-sent" : "cmu-files-clean";
        DraftStatus.Text = Loc.GetString(status);
        DraftStatus.ToolTip = !unlocked && loaded
            ? Loc.GetString("cmu-files-lock-help", ("limit", limit))
            : _sent ? Loc.GetString("cmu-files-sent-tip") : DraftStatus.Text;
        DraftStatus.FontColorOverride = loaded && (!unlocked || dirty)
            ? CrtTerminalPalette.Caution
            : _sent ? CrtTerminalPalette.TextBright : CrtTerminalPalette.Text;
    }
}
