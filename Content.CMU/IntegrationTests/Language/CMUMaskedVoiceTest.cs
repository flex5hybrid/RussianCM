using Content.Client.UserInterface.Systems.Chat;
using Content.IntegrationTests.Fixtures;
using Content.Server.Chat.Systems;
using Content.Shared.CMU14.Language;
using Robust.Client.UserInterface;

namespace Content.IntegrationTests.CMU14.Language;

public sealed class CMUMaskedVoiceTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task ListenersHearMaskedSpeechOnlyWhileDisguised()
    {
        var map = await Pair.CreateTestMap();
        var session = ServerSession!;
        var original = session.AttachedEntity;
        var controller = Client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
        var messages = new List<ChatMessage>();
        var maskedName = Server.ResolveDependency<ILocalizationManager>().GetString("cmu-masked-voice-name");
        const string realName = "Kameron Cook";
        EntityUid speaker = default;
        NetEntity speakerNet = default;
        EntityUid listener = default;
        EntityUid wrap = default;

        await Client.WaitPost(() => controller.MessageAdded += messages.Add);
        try
        {
            await Server.WaitPost(() =>
            {
                speaker = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                speakerNet = SEntMan.GetNetEntity(speaker);
                listener = SSpawnAtPosition("CMMobHuman", map.GridCoords);
                wrap = SSpawnAtPosition("RMCMaskScarfAlpha", map.GridCoords);
                Server.System<MetaDataSystem>().SetEntityName(speaker, realName);
                Server.PlayerMan.SetAttachedEntity(session, speaker);
            });
            await Pair.RunUntilSynced();

            async Task RequestMask(bool enabled)
            {
                await Client.WaitPost(() => CEntMan.EntityNetManager.SendSystemNetworkMessage(new SetMaskedVoiceEvent(enabled)));
                await Pair.RunTicksSync(5);
            }

            await RequestMask(true);
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.HasComponent<MaskedVoiceComponent>(speaker), Is.False);
                Assert.That(Server.System<InventorySystem>().TryEquip(speaker, wrap, "neck"), Is.True);
            });
            await Pair.RunUntilSynced();
            await Server.WaitAssertion(() => Assert.That(SComp<MaskedVoiceComponent>(speaker).Enabled, Is.False));
            await RequestMask(true);
            await Pair.RunUntilSynced();
            await Client.WaitAssertion(() =>
                Assert.That(CEntMan.GetComponent<MaskedVoiceComponent>(CEntMan.GetEntity(speakerNet)).Enabled, Is.True));
            await RequestMask(false);
            await Server.WaitAssertion(() => Assert.That(SComp<MaskedVoiceComponent>(speaker).Enabled, Is.False));
            await RequestMask(true);

            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, listener));
            await Pair.RunUntilSynced();
            await Server.WaitAssertion(() =>
            {
                var chat = Server.System<ChatSystem>();
                chat.TrySendInGameICMessage(speaker, "Can you hear me?", InGameICChatType.Speak, hideChat: false);
                chat.TrySendInGameICMessage(speaker, "Quietly.", InGameICChatType.Whisper, hideChat: false);
                Assert.That(Server.System<InventorySystem>().TryUnequip(speaker, "neck", out _), Is.True);
                // Speak in the same tick, before the queued identity update runs.
                chat.TrySendInGameICMessage(speaker, "It's me.", InGameICChatType.Speak, hideChat: false);
            });
            await Pair.RunTicksSync(5);
            await Client.WaitAssertion(() =>
            {
                var fromSpeaker = messages.Where(m => m.SenderEntity == speakerNet).ToList();
                var local = fromSpeaker.Where(m => m.Channel == ChatChannel.Local).ToList();
                Assert.That(local, Has.Count.EqualTo(2));
                Assert.That(local[0].WrappedMessage, Does.Contain(maskedName).And.Not.Contain(realName));
                Assert.That(local[1].WrappedMessage, Does.Contain(realName));
                var whisper = fromSpeaker.Single(m => m.Channel == ChatChannel.Whisper);
                Assert.That(whisper.WrappedMessage, Does.Contain(maskedName).And.Not.Contain(realName));
            });
            await Server.WaitAssertion(() =>
            {
                Assert.That(SEntMan.HasComponent<MaskedVoiceComponent>(speaker), Is.False);
                Assert.That(Server.System<InventorySystem>().TryEquip(speaker, wrap, "neck"), Is.True);
            });
            await Pair.RunTicksSync(2);
            await Server.WaitAssertion(() => Assert.That(SComp<MaskedVoiceComponent>(speaker).Enabled, Is.False));
        }
        finally
        {
            await Client.WaitPost(() => controller.MessageAdded -= messages.Add);
            await Server.WaitPost(() => Server.PlayerMan.SetAttachedEntity(session, original));
        }
    }
}
