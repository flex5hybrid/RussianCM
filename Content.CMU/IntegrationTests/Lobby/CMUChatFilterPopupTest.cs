using Content.Client.Lobby.UI;
using Content.Client.UserInterface.Systems.Chat.Controls;
using Content.IntegrationTests.Fixtures;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture]
public sealed class CMUChatFilterPopupTest : GameTest
{
    public override PoolSettings PoolSettings => new() { InLobby = true };

    [Test]
    public async Task ClosedFiltersDeferRowsAndReopenWithCurrentSettings()
    {
        var ui = Client.ResolveDependency<IUserInterfaceManager>();
        var chat = ((LobbyGui) ui.ActiveScreen!).Chat;
        var input = chat.ChatInput.Input;
        var popup = chat.ChatInput.FilterButton.Popup;
        var rows = popup.FindControl<BoxContainer>("StyleRows");
        var filters = popup.FindControl<BoxContainer>("FilterVBox");
        var initialText = input.Text;
        ChannelFilterCheckbox checkbox = null!;

        try
        {
            await Client.WaitAssertion(() =>
            {
                var initialRow = rows.Children.FirstOrDefault();
                chat.SetForceLegacyPresentation(true);
                Assert.That(rows.Children.FirstOrDefault(), Is.SameAs(initialRow));
                input.Text = "unsent message";
                popup.Open();
                Assert.That(rows.ChildCount, Is.Positive);
                checkbox = filters.Children.OfType<ChannelFilterCheckbox>().First();
                Assert.That(checkbox.Disabled, Is.False);
                Assert.That(checkbox.Pressed, Is.True);
            });

            await Pair.RunTicksSync(1);
            var click = new ScreenCoordinates(checkbox.GlobalPixelPosition, checkbox.Root!.Window!.Id);
            foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
                await Client.DoGuiEvent(checkbox, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick,
                    state, click, true, default, default));

            await Client.WaitAssertion(() =>
            {
                Assert.That(checkbox.Pressed, Is.False);
                var firstRow = rows.Children.First();
                popup.Close();
                popup.Open();
                Assert.That(rows.Children.First(), Is.SameAs(firstRow));
                Assert.That(checkbox.Pressed, Is.False);

                chat.SetForceLegacyPresentation(false);
                Assert.That(checkbox.Disabled, Is.True, "The modern All tab is read-only.");
                popup.Close();
                chat.SetForceLegacyPresentation(true);
                Assert.That(checkbox.Disabled, Is.True, "Closed settings should wait until the next open.");
                popup.Open();
                Assert.That(checkbox.Disabled, Is.False);
                Assert.That(checkbox.Pressed, Is.True);
                Assert.That(input.Text, Is.EqualTo("unsent message"));
            });
        }
        finally
        {
            await Client.WaitPost(() =>
            {
                popup.Close();
                chat.SetForceLegacyPresentation(false);
                input.Text = initialText;
            });
        }
    }
}
