using System.Linq;
using Content.Client.Lobby.UI;
using Content.Client.Lobby.UI.ProfileEditorControls;
using Content.Client.Lobby.UI.Roles;
using Content.IntegrationTests.Fixtures;
using Content.IntegrationTests.Pair;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture, NonParallelizable]
public sealed class CmuPersonnelEditorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true };

    [Test]
    public async Task FolderSwitchKeepsDraftAndPreviewControlsAreLocal()
    {
        var lobby = (LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
        var editor = await Open(lobby);
        var tabs = editor.FindControl<TabContainer>("TabContainer");
        var previous = tabs.CurrentTab;
        var zoom = editor.FindControl<Button>("FaceZoom");
        var clothes = editor.FindControl<Button>("ShowClothes");
        var rotate = editor.FindControl<Button>("SpriteRotateLeft");
        var sprite = editor.FindControl<ProfilePreviewSpriteView>("SpriteView");
        try
        {
            await Click(editor.FindControl<Button>("FileSection"));
            await Client.WaitPost(() =>
            {
                var identity = editor.FindControl<BoxContainer>("IdentitySheet");
                tabs.CurrentTab = identity.GetPositionInParent();
                editor.FindControl<LineEdit>("FirstNameEdit").SetText("Ёлка", true);
            });
            var draft = editor.Profile;
            var original = sprite.OverrideDirection;
            await Click(editor.FindControl<Button>("LookSection"));
            await Client.WaitAssertion(() => Assert.That(clothes.Pressed, Is.False,
                "Appearance opens without the helmet, even if the on-duty preview has gear."));
            await Click(zoom);
            await Click(rotate);
            await Click(clothes);
            await Client.WaitAssertion(() => Assert.That(clothes.Pressed, Is.True));
            await Click(clothes);
            await Client.WaitAssertion(() =>
            {
                Assert.That(editor.FindControl<CmuPersonnelPortrait>("Portrait").CloseUp, Is.True);
                Assert.That(sprite.OverrideDirection, Is.Not.EqualTo(original));
                Assert.That(sprite.Entity, Is.Not.Null);
                Assert.That(editor.FindControl<Label>("PreviewJobLabel").Visible, Is.False);
                Assert.That(editor.IsDirty, Is.True);
                Assert.That(editor.Profile, Is.SameAs(draft));
                Assert.That(editor.Profile!.Name, Does.Contain("Ёлка"));
            });
            await Click(editor.FindControl<Button>("FileSection"));
            await Client.WaitAssertion(() =>
            {
                Assert.That(clothes.Pressed, Is.True, "The on-duty uniform setting should survive a trip to Appearance.");
                var first = editor.FindControl<LineEdit>("FirstNameEdit");
                Assert.That(first.VisibleInTree, Is.True);
                Assert.That(first.Text, Is.EqualTo("Ёлка"));
                Assert.That(editor.FindControl<RichTextLabel>("FileName").GetMessage(), Does.Contain("Ёлка"));
            });
        }
        finally
        {
            if (zoom.Pressed)
                await Click(zoom);
            if (editor.FindControl<Button>("LookSection").Pressed && clothes.Pressed)
                await Click(clothes);
            await Click(editor.FindControl<Button>("SpriteRotateRight"));
            await Close(lobby, editor, previous);
        }
    }

    [Test]
    public async Task MedicalDraftAndCounterSurviveFolderSwitch()
    {
        var lobby = (LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
        var editor = await Open(lobby);
        var tabs = editor.FindControl<TabContainer>("TabContainer");
        var previous = tabs.CurrentTab;
        var scroll = editor.FindControl<ScrollContainer>("RecordScroll");
        var medical = editor.FindControl<TextEdit>("MedicalRecordEdit");
        var count = editor.FindControl<Label>("MedicalRecordCount");
        try
        {
            await Client.WaitPost(() => tabs.CurrentTab = scroll.Parent!.GetPositionInParent());
            await Pair.RunTicksSync(2);
            await Client.WaitAssertion(() =>
            {
                Assert.That(medical.VisibleInTree, Is.True);
                Assert.That(editor.FindControl<BoxContainer>("RecordTabs").ChildCount, Is.EqualTo(6));
                medical.CursorPosition = medical.SelectionStart = default;
                medical.InsertAtCursor("Аллергия");
                Assert.That(editor.Profile!.MedicalRecord, Does.StartWith("Аллергия"));
                Assert.That(count.Text, Does.StartWith($"{medical.TextLength} / "));
                Assert.That(editor.IsDirty, Is.True);
            });
            var draft = editor.Profile;
            await Click(editor.FindControl<Button>("LookSection"));
            await Click(editor.FindControl<Button>("FileSection"));
            await Client.WaitAssertion(() =>
            {
                Assert.That(medical.VisibleInTree, Is.True);
                Assert.That(editor.Profile, Is.SameAs(draft));
                Assert.That(count.Text, Does.StartWith($"{medical.TextLength} / "));
            });
        }
        finally
        {
            await Client.WaitPost(() => medical.CursorPosition = medical.SelectionStart = default);
            await Close(lobby, editor, previous);
        }
    }

    [Test]
    public async Task EmptySearchAndResetDoNotEditPrioritiesOrLoseRows()
    {
        var lobby = (LobbyGui) Client.ResolveDependency<IUserInterfaceManager>().ActiveScreen!;
        var editor = await Open(lobby);
        var tabs = editor.FindControl<TabContainer>("TabContainer");
        var previous = tabs.CurrentTab;
        LineEdit? search = null;
        try
        {
            await Client.WaitPost(() =>
            {
                tabs.CurrentTab = editor.FindControl<TabContainer>("ColonyFallTabs").Parent!.GetPositionInParent();
            });
            await Pair.RunTicksSync(2);
            await Client.WaitAssertion(() =>
            {
                var jobs = editor.FindControl<BoxContainer>("ColonyCivilianJobList");
                var visible = jobs.Children.SelectMany(group => group.Children).SelectMany(row => row.Children)
                    .OfType<RequirementsSelector>().Where(item => item.VisibleInTree).ToArray();
                Assert.That(visible, Is.Not.Empty);
                var row = visible[0];
                var priority = row.Selected;
                var dirty = editor.IsDirty;
                var profile = editor.Profile;
                search = jobs.Parent!.Parent!.Children.OfType<BoxContainer>()
                    .SelectMany(directory => directory.Children)
                    .SelectMany(item => item.Children).OfType<LineEdit>().Single(line => line.Name == "JobSearch");
                search.SetText("no_such_specialty_84293", true);
                Assert.That(visible.Any(r => r.VisibleInTree), Is.False);
                search.SetText(string.Empty, true);
                Assert.That(visible.All(r => r.VisibleInTree), Is.True);
                Assert.That(row.Selected, Is.EqualTo(priority));
                Assert.That(editor.Profile, Is.SameAs(profile));
                Assert.That(editor.IsDirty, Is.EqualTo(dirty));
            });
        }
        finally
        {
            await Client.WaitPost(() => search?.SetText(string.Empty, true));
            await Close(lobby, editor, previous);
        }
    }

    private async Task<HumanoidProfileEditor> Open(LobbyGui lobby)
    {
        await Client.WaitPost(() => lobby.SwitchState(LobbyGui.LobbyGuiState.CharacterSetup));
        await Pair.RunTicksSync(3);
        var setup = lobby.CharacterSetupState.Children.OfType<CharacterSetupGui>().Single();
        return setup.FindControl<BoxContainer>("CharEditor").Children.OfType<HumanoidProfileEditor>().Single();
    }

    private async Task Close(LobbyGui lobby, HumanoidProfileEditor editor, int tab)
    {
        await Client.WaitPost(() =>
        {
            editor.FindControl<TabContainer>("TabContainer").CurrentTab = tab;
            editor.ResetToDefault();
            lobby.SwitchState(LobbyGui.LobbyGuiState.Default);
        });
    }

    private async Task Click(Control control)
    {
        var point = new ScreenCoordinates(control.GlobalPixelPosition, control.Root!.Window!.Id);
        foreach (var key in new[] { BoundKeyState.Down, BoundKeyState.Up })
            await Client.DoGuiEvent(control, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                key, point, true, default, default));
        await Pair.RunTicksSync(2);
    }
}
