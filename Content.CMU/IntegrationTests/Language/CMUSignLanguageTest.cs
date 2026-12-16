using System.Numerics;
using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Server.Chat.Systems;
using Content.Server._RMC14.Language.Systems;
using Content.Shared.Chat;
using Content.Shared.CMU14.Traits.Conditions;
using Content.Shared.Speech.Components;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.CMU14.Language;

[TestFixture]
public sealed class CMUSignLanguageTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestCase("SignLanguage")]
    [TestCase("TacticalSignLanguage")]
    public async Task SignedMessagesBypassVocalAndHearingEffects(string language)
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var original = session.AttachedEntity;
        var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
        var messages = new List<ChatMessage>();
        EntityUid speaker = default;
        NetEntity speakerNet = default;
        const string line = "Six silver stars shine across the sea.";

        await Client.WaitPost(() => controller.MessageAdded += messages.Add);
        try
        {
            await Server.WaitPost(() =>
            {
                speaker = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                speakerNet = SEntMan.GetNetEntity(speaker);
                var listener = SSpawnAtPosition("CMMobHuman", map.GridCoords.Offset(new Vector2(5, 0)));
                var languages = Server.System<LanguageSystem>();
                languages.SetExclusiveLanguage(speaker, language);
                languages.SetExclusiveLanguage(listener, language);
                SEntMan.EnsureComponent<FrontalLispComponent>(speaker);
                SEntMan.EnsureComponent<CMUHardOfHearingComponent>(listener);
                Server.PlayerMan.SetAttachedEntity(session, listener);
            });
            await Pair.RunUntilSynced();
            await Server.WaitAssertion(() =>
            {
                var chat = Server.System<ChatSystem>();
                Assert.That(chat.TransformSpeech(speaker, line), Is.Not.EqualTo(line));
                chat.TrySendInGameICMessage(speaker, line, InGameICChatType.Speak, hideChat: false);
            });
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() =>
            {
                var local = messages.Single(m => m.SenderEntity == speakerNet && m.Channel == ChatChannel.Local);
                Assert.That(local.Message, Is.EqualTo(line));
            });
        }
        finally
        {
            await Client.WaitPost(() => controller.MessageAdded -= messages.Add);
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, original));
        }
    }
}
