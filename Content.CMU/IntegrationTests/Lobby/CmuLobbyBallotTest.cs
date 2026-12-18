using System.Linq;
using Content.Client.CMU14.Interface;
using Content.Client.CMU14.UserInterface;
using Content.Client.Voting;
using Content.Client.Voting.UI;
using Content.IntegrationTests.Fixtures;
using Content.Shared.CCVar;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.CMU14.Lobby;

[TestFixture, NonParallelizable]
public sealed class CmuLobbyBallotTest : GameTest
{
    // The local CRT preference changes the client stylesheet shared with other lobby tests.
    public override PoolSettings PoolSettings => new() { InLobby = true, Dirty = true };

    [Test]
    public async Task CompactBallotRespectsVisibilityDeadlineAndOriginalControls()
    {
        await Client.WaitAssertion(() =>
        {
            var crt = Client.CfgMan.GetCVar(CCVars.CrtUiEnabled);
            var host = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
            try
            {
                Client.CfgMan.SetCVar(CCVars.CrtUiEnabled, true);
                var now = Client.ResolveDependency<IGameTiming>().RealTime;
                var vote = new VoteManager.ActiveVote(17)
                {
                    Title = "Route [A]",
                    Initiator = "Command",
                    StartTime = now,
                    EndTime = now + TimeSpan.FromMinutes(3),
                    Entries =
                    [
                        new VoteManager.VoteEntry("Alpha") { Votes = 7 },
                        new VoteManager.VoteEntry("Beta") { Votes = 3 },
                    ],
                };
                var popup = new VotePopup(vote);
                host.AddChild(popup);
                popup.UpdateData();
                var options = popup.FindControl<GridContainer>("VoteOptionsContainer");
                var first = options.Children.OfType<Button>().First();
                var originalWidth = first.MinWidth;
                VotePopup.FitInLobby(host, true, 278, 188);

                Assert.That(options.Columns, Is.EqualTo(1));
                Assert.That(first.MinWidth, Is.Zero);
                Assert.That(first.Label.Visible, Is.False);
                Assert.That(first.ToolTip, Does.Not.Contain("7"));
                Assert.That(((CmuVoteBarStyleBox) first.StyleBoxOverride!).Fraction, Is.Zero);
                Assert.That(first.Children.OfType<Label>().Any(c => c.Visible && c.Text == "7"), Is.False);

                vote.DisplayVotes = true;
                vote.OurVote = 0;
                popup.UpdateData();
                var bar = (CmuVoteBarStyleBox) first.StyleBoxOverride!;
                Assert.That(bar.Fraction, Is.EqualTo(0.7f).Within(0.001f));
                Assert.That(bar.IsOurVote, Is.True);
                Assert.That(first.Children.OfType<Label>().Any(c => c.Visible && c.Text == "7"), Is.True);

                vote.DisplayVotes = false;
                vote.EndTime = now;
                popup.UpdateData();
                Assert.That(first.Disabled, Is.True);
                Assert.That(((CmuVoteBarStyleBox) first.StyleBoxOverride!).Fraction, Is.Zero);
                vote.EndTime = now + TimeSpan.FromMinutes(1);
                popup.UpdateData();
                Assert.That(first.Disabled, Is.False);

                VotePopup.FitInLobby(host, false, 278, 188);
                Assert.That(options.Children.OfType<Button>().First(), Is.SameAs(first));
                Assert.That(first.Label.Visible, Is.True);
                Assert.That(first.MinWidth, Is.EqualTo(originalWidth));
                Assert.That(first.Pressed, Is.True);
            }
            finally
            {
                host.Release();
                Client.CfgMan.SetCVar(CCVars.CrtUiEnabled, crt);
            }
        });
    }
}
