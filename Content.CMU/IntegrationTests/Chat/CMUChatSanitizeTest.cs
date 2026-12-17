using Content.IntegrationTests.Fixtures;
using Content.Server._RMC14.Chat.Chat;

namespace Content.IntegrationTests.CMU14.Chat;

public sealed class CMUChatSanitizeTest : GameTest
{
    [Test]
    public async Task AdminReferencesSurviveFactionReplacements()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var chat = Server.System<CMChatSystem>();
            var marine = SEntMan.SpawnAttachedTo("CMMobHuman", map.GridCoords);
            var xeno = SEntMan.SpawnAttachedTo("CMXenoDrone", map.GridCoords);
            const string message = "Admins, admin, admins, eorg";
            Assert.That(chat.SanitizeMessageReplaceWords(marine, message), Is.EqualTo("Admins, admin, admins, warcrimes"));
            Assert.That(chat.SanitizeMessageReplaceWords(xeno, message), Is.EqualTo("Admins, admin, admins, sister harm"));
        });
    }
}
