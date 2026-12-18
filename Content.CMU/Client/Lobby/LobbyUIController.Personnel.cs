using Content.Client.Lobby.UI;
using Content.Shared.CCVar;
using Content.Shared.Preferences;

namespace Content.Client.Lobby;

public sealed partial class LobbyUIController
{
    private int SlotLimit => _configurationManager.GetCVar(CCVars.GameMaxCharacterSlots);

    private void PersonnelTone(bool confirm = false)
        => (_stateManager.CurrentState as LobbyState)?.Lobby?.PlayPersonnelTone(confirm);

    private void BindPersonnel(CharacterSetupGui setup)
    {
        setup.SaveRequested += SaveProfile;
        setup.CloseButton.OnPressed += _ => OpenSavePanel();
        setup.ResetRequested += () => OpenSavePanel("cmu-files-discard", () =>
        {
            setup.ProfileEditor.CloseJobWindows();
            ReloadCharacterSetup();
        }, discardOnly: true);

        setup.SelectCharacter += slot =>
        {
            if (EditedSlot == slot)
            {
                setup.FileOpened();
                return;
            }

            OpenSavePanel("cmu-files-switch", () =>
            {
                setup.ProfileEditor.CloseJobWindows();
                _preferencesManager.SelectCharacter(slot);
                ReloadCharacterSetup();
                setup.FileOpened();
            }, () => IsSelectable(slot));
        };

        setup.CreateRequested += () =>
        {
            if (FreeSlot() is not { } slot)
                return;

            OpenSavePanel("cmu-files-create", () =>
            {
                setup.ProfileEditor.CloseJobWindows();
                var profile = HumanoidCharacterProfile.Random().WithJobFromCvar(_configurationManager);
                _preferencesManager.CreateCharacter(profile);
                // CreateCharacter updates the local dictionary but retains its previous selection.
                _preferencesManager.SelectCharacter(slot);
                setup.FileOpened(created: true);
                ReloadCharacterSetup();
            }, () => FreeSlot() == slot);
        };

        setup.DeleteCharacter += slot =>
        {
            if (!IsSelectable(slot) || slot == EditedSlot || _preferencesManager.Preferences?.SelectedCharacterIndex == slot)
                return;

            _preferencesManager.DeleteCharacter(slot);
            // Deleting another file must leave the current draft intact.
            setup.ReloadCharacterPickers();
            PersonnelTone(true);
        };
    }

    private int? FreeSlot()
        => _preferencesManager.Settings is { } settings && _preferencesManager.Preferences is { } prefs
            ? CmuPersonnelFiles.FreeSlot(prefs.Characters, SlotLimit, settings.MaxCharacterSlots)
            : null;

    private bool IsSelectable(int slot)
        => CmuPersonnelFiles.InRange(slot, SlotLimit)
           && _preferencesManager.Preferences?.Characters.ContainsKey(slot) == true;

    private bool CanSaveDraft()
        => _profileEditor is { CanSaveDraft: true }
           && EditedSlot is { } slot && IsSelectable(slot)
           && _preferencesManager.Preferences?.SelectedCharacterIndex == slot;

    private bool TrySaveDraft()
    {
        if (!CanSaveDraft() || EditedProfile is not { } draft || EditedSlot is not { } slot)
            return false;

        _preferencesManager.UpdateCharacter(draft, slot);
        return true;
    }

    private void OpenSavePanel(string question, Action proceed, Func<bool>? valid = null, bool discardOnly = false)
    {
        if (_savePanel is { IsOpen: true } || _profileEditor is not { } editor || valid?.Invoke() == false)
            return;

        PersonnelTone();
        if (editor.Profile == null || !editor.IsDirty)
        {
            proceed();
            return;
        }

        var slot = EditedSlot;
        var panel = new CharacterSetupGuiSavePanel();
        _savePanel = panel;
        panel.Prompt.SetMessage(Loc.GetString(question));
        if (discardOnly)
        {
            panel.SaveButton.Visible = false;
            panel.NoSaveButton.Text = Loc.GetString("cmu-files-discard-action");
            panel.CancelButton.Text = Loc.GetString("cmu-files-keep");
        }

        void UpdateButtons()
        {
            var stale = editor != _profileEditor || slot != EditedSlot || valid?.Invoke() == false;
            panel.SaveButton.Disabled = stale || !CanSaveDraft();
            panel.NoSaveButton.Disabled = stale;
        }

        void Finish(bool save)
        {
            UpdateButtons();
            if (!panel.IsOpen || panel.NoSaveButton.Disabled || save && !TrySaveDraft())
                return;

            panel.Close();
            PersonnelTone(save);
            proceed();
        }

        panel.SaveButton.OnPressed += _ => Finish(true);
        panel.NoSaveButton.OnPressed += _ => Finish(false);
        editor.DraftChanged += UpdateButtons;
        _configurationManager.OnValueChanged(CCVars.GameMaxCharacterSlots, SlotsChanged);
        void SlotsChanged(int _) => UpdateButtons();

        panel.OnClose += () =>
        {
            editor.DraftChanged -= UpdateButtons;
            _configurationManager.UnsubValueChanged(CCVars.GameMaxCharacterSlots, SlotsChanged);
            _savePanel = null;
        };
        UpdateButtons();
        panel.OpenCentered();
    }
}
