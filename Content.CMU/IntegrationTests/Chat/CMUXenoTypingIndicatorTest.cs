using System.Numerics;
using System.Reflection;
using Content.IntegrationTests.Fixtures;
using Content.Shared.Chat.TypingIndicator;
using Robust.Client.GameObjects;

namespace Content.IntegrationTests.CMU14.Chat;

public sealed class CMUXenoTypingIndicatorTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [TestCase("CMUMobYautja")]
    [TestCase("CMMobHuman")]
    public async Task XenoObserverSeesNearbySpeakersTypingLayer(string prototype)
    {
        var map = await Pair.CreateTestMap();
        var speakerSession = (await Server.AddDummySessions(1))[0];
        EntityUid speaker = default;
        NetEntity speakerNet = default;
        await Server.WaitPost(() =>
        {
            var observer = SEntMan.SpawnEntity("CMXenoDrone", map.GridCoords);
            speaker = SEntMan.SpawnEntity(prototype, map.GridCoords.Offset(Vector2.UnitX));
            speakerNet = SEntMan.GetNetEntity(speaker);
            Server.PlayerMan.SetAttachedEntity(ServerSession!, observer);
            Server.PlayerMan.SetAttachedEntity(speakerSession, speaker);
        });

        // The connected client observes the bubble. Deliver the dummy speaker's chat input
        // to the same server handler used by local chat and the translator.
        var onTyping = typeof(SharedTypingIndicatorSystem).GetMethod("OnTypingChanged",
            BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var state in new[] { TypingIndicatorState.Idle, TypingIndicatorState.Typing, TypingIndicatorState.None })
        {
            await Server.WaitPost(() => onTyping.Invoke(Server.System<SharedTypingIndicatorSystem>(),
                [new TypingChangedEvent(state), new EntitySessionEventArgs(speakerSession)]));
            await Pair.RunUntilSynced();
            await Client.WaitAssertion(() =>
            {
                Client.System<AppearanceSystem>().FrameUpdate(0);
                var sprites = Client.System<SpriteSystem>();
                var actor = CEntMan.GetEntity(speakerNet);
                Assert.That(sprites.LayerMapTryGet(actor, TypingIndicatorLayers.Base, out var index, false), Is.True);
                Assert.That(sprites.TryGetLayer(actor, index, out var layer, false), Is.True);
                Assert.That(layer!.Visible, Is.EqualTo(state != TypingIndicatorState.None));
                if (state != TypingIndicatorState.None)
                {
                    var appearance = Client.System<SharedAppearanceSystem>();
                    Assert.That(appearance.TryGetData<TypingIndicatorState>(actor, TypingIndicatorVisuals.State,
                        out var received), Is.True);
                    Assert.That(received, Is.EqualTo(state));
                }
            });
        }
    }
}
