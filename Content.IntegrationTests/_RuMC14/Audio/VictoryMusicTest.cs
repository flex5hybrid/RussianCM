using Content.IntegrationTests.Fixtures;
using Content.Server._RuMC14.Audio;
using Robust.Shared.Audio;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests._RuMC14.Audio;

public sealed class VictoryMusicTest : GameTest
{
    [TestPrototypes]
    private const string EmptyCollection = """
- type: rucmVictoryMusic
  id: empty_victory_test
  tracks: []
""";

    [Test]
    public async Task FactionPlaylistUsesExistingTracksAndCanBeEmpty()
    {
        await Server.WaitAssertion(() =>
        {
            var system = SEntMan.System<RuMCVictoryMusicSystem>();
            string[] allowed =
            [
                "/Audio/CMU14/RoundEnd/winning_triumph1.ogg",
                "/Audio/CMU14/RoundEnd/winning_triumph2.ogg",
            ];
            foreach (var faction in new[] { "GOVFOR", "opfor" })
            {
                var selection = (ResolvedPathSpecifier?) system.Pick(faction);
                Assert.That(selection, Is.Not.Null);
                Assert.That(selection!.Path.ToString(), Is.AnyOf(allowed));
            }

            Assert.That(system.Pick("empty_victory_test"), Is.Null);
        });
    }
}
