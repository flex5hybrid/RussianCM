using System.Linq;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Preferences;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CmuPersonnelSlotsTest
{
    [Test]
    public void SlotRangeIsBoundedByLiveLimitAndCreationSnapshot()
    {
        var files = new Dictionary<int, HumanoidCharacterProfile> { [0] = new(), [2] = new(), [7] = new() };
        Assert.That(CmuPersonnelFiles.FreeSlot(files, 2, 8), Is.EqualTo(1));
        Assert.That(CmuPersonnelFiles.FreeSlot(files, 8, 1), Is.Null);
        Assert.That(CmuPersonnelFiles.FreeSlot(files, 1, 8), Is.Null);
        Assert.That(CmuPersonnelFiles.FreeSlot(files, 0, 8), Is.Null);
        Assert.That(CmuPersonnelFiles.InRange(-1, 2), Is.False);
        Assert.That(CmuPersonnelFiles.InRange(1, 2), Is.True);
        Assert.That(CmuPersonnelFiles.InRange(2, 2), Is.False);
    }
}

[TestFixture, NonParallelizable]
public sealed class CmuPersonnelFilesTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task DraftRemainsAttachedToItsSlotUntilSwitchIsConfirmed()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var lobby = (LobbyGui) ui.ActiveScreen!;
        var prefs = Client.ResolveDependency<IClientPreferencesManager>();
        await Client.WaitPost(() => lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup));
        await Pair.RunTicksSync(3);
        var setup = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
        var editor = setup.ProfileEditor;
        var original = prefs.Preferences!;
        var selected = original.SelectedCharacterIndex;
        var search = setup.FindControl<LineEdit>("FileSearch");
        var toggle = setup.FindControl<Button>("FileToggle");
        var create = setup.FindControl<Button>("CreateCharacterButton");
        var save = setup.FindControl<Button>("SaveDraftButton");
        var first = editor.FindControl<LineEdit>("FirstNameEdit");
        var last = editor.FindControl<LineEdit>("LastNameEdit");
        var cards = setup.FindControl<BoxContainer>("Characters");
        CharacterSetupGuiSavePanel? Prompt() => ui.WindowRoot.Children.OfType<CharacterSetupGuiSavePanel>().SingleOrDefault();
        CharacterPickerButton Active() => cards.Children.OfType<CharacterPickerButton>().Single(card => card.Pressed);
        var wasOpen = toggle.Pressed;
        try
        {
            if (!toggle.Pressed)
                await Click(toggle);

            await Client.WaitPost(() => first.SetText(first.Text == "Марина" ? "Вера" : "Марина", true));
            var draft = editor.Profile;
            await Click(Active());
            await Client.WaitAssertion(() =>
            {
                Assert.That(editor.IsDirty, Is.True);
                Assert.That(editor.Profile, Is.SameAs(draft));
                Assert.That(Prompt(), Is.Null);
            });

            if (!toggle.Pressed)
                await Click(toggle);
            await Click(create);
            await Click(Prompt()!.CancelButton);
            await Client.WaitAssertion(() =>
            {
                Assert.That(editor.Profile, Is.SameAs(draft));
                Assert.That(prefs.Preferences, Is.SameAs(original));
            });

            await Click(create);
            await Click(Prompt()!.NoSaveButton);
            var created = prefs.Preferences!.SelectedCharacterIndex;
            var savedName = first.Text == "Анна" ? "Вера" : "Анна";
            await Client.WaitAssertion(() =>
            {
                Assert.That(created, Is.Not.EqualTo(selected));
                Assert.That(editor.CharacterSlot, Is.EqualTo(created));
                Assert.That(editor.IsDirty, Is.False);
                Assert.That(prefs.Preferences!.Characters[selected], Is.SameAs(original.SelectedCharacter));
                first.SetText(savedName, true);
                last.SetText("Рябова", true);
            });
            await Click(save);
            await Client.WaitAssertion(() =>
            {
                Assert.That(save.Disabled, Is.True);
                Assert.That(prefs.Preferences!.Characters[created].Name, Does.Contain(savedName));
                first.SetText(string.Empty, true);
                last.SetText(string.Empty, true);
                Assert.That(save.Disabled, Is.True);
            });
            if (!toggle.Pressed)
                await Click(toggle);

            var prior = cards.Children.OfType<CharacterPickerButton>()
                .ElementAt(prefs.Preferences!.Characters.Keys.Order().ToList().IndexOf(selected));
            await Click(prior);
            await Client.WaitAssertion(() =>
            {
                Assert.That(Prompt()!.SaveButton.Disabled, Is.True);
                Assert.That(Active(), Is.Not.SameAs(prior));
            });
            await Click(Prompt()!.CancelButton);
            await Click(setup.FindControl<Button>("ResetDraftButton"));
            await Client.WaitAssertion(() => Assert.That(Prompt()!.SaveButton.Visible, Is.False));
            await Click(Prompt()!.NoSaveButton);
            await Client.WaitAssertion(() =>
            {
                Assert.That(first.Text, Is.EqualTo(savedName));
                Assert.That(editor.IsDirty, Is.False);
                first.SetText("Ольга", true);
                last.SetText("Рябова", true);
                search.SetText("no_matching_file_12345", true);
            });
            await Client.WaitAssertion(() =>
            {
                Assert.That(setup.FindControl<Label>("FileEmpty").Visible, Is.True);
                Assert.That(editor.IsDirty, Is.True);
                search.SetText(string.Empty, true);
            });
            prior = cards.Children.OfType<CharacterPickerButton>()
                .ElementAt(prefs.Preferences!.Characters.Keys.Order().ToList().IndexOf(selected));
            await Click(prior);
            await Click(Prompt()!.SaveButton);
            await Client.WaitAssertion(() =>
            {
                Assert.That(Prompt(), Is.Null);
                Assert.That(editor.CharacterSlot, Is.EqualTo(selected));
                Assert.That(prefs.Preferences!.Characters[created].Name, Does.Contain("Ольга"));
                Assert.That(editor.IsDirty, Is.False);
                Assert.That(save.Disabled, Is.True);

                // Bulk changes (imports and randomization) use the same entry point as opening a slot.
                var loaded = editor.Profile!;
                var imported = loaded.WithAge(loaded.Age == 30 ? 31 : 30);
                editor.SetProfile(imported, selected);
                Assert.That(editor.IsDirty, Is.True);
                editor.SetProfile(imported, selected);
                Assert.That(editor.IsDirty, Is.True);
                editor.SetProfile(loaded, selected);
                Assert.That(editor.IsDirty, Is.False);
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                Prompt()?.Close();
                if (prefs.Preferences!.SelectedCharacterIndex != selected)
                    prefs.SelectCharacter(selected);
                foreach (var slot in prefs.Preferences!.Characters.Keys.Except(original.Characters.Keys).ToArray())
                    prefs.DeleteCharacter(slot);
                search.SetText(string.Empty, true);
                editor.ResetToDefault();
                setup.ReloadCharacterPickers();
            });
            if (wasOpen != toggle.Pressed)
                await Click(toggle);
            await Client.WaitPost(() => lobby.SwitchState(LobbyGui.LobbyGuiState.Default));
            await Pair.RunTicksSync(2);
        }
    }

    private async Task Click(Control control)
    {
        var position = new ScreenCoordinates(control.GlobalPixelPosition, control.Root!.Window!.Id);
        foreach (var key in new[] { BoundKeyState.Down, BoundKeyState.Up })
            await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                key, position, true, default, default));
        await Pair.RunTicksSync(2);
    }
}
