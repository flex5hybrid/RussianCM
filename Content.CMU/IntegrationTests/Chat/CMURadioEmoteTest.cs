#pragma warning disable RA0002 // The test sets up radio component state directly.

using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.Chat.Systems;
using Content.Server.CMU14.Radio;
using Content.Shared.Chat;
using Content.Shared.CMU14.Intel;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Chat;

[TestFixture]
public sealed class CMURadioEmoteTest : GameTest
{
    [Test]
    public async Task RadioEmoteReadsAsAnActionOnTheNet()
    {
        var map = await Pair.CreateTestMap();

        await Server.WaitAssertion(() =>
        {
            _ = Server.System<CMURadioEmoteProbeSystem>();
            var chat = Server.System<ChatSystem>();

            var speaker = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);
            SEntMan.EnsureComponent<IntrinsicRadioTransmitterComponent>(speaker);
            SEntMan.EnsureComponent<TelecomExemptComponent>(speaker);
            SEntMan.System<MetaDataSystem>().SetEntityName(speaker, "Smith");

            var receiver = SEntMan.SpawnEntity(null, map.GridCoords);
            var radio = SEntMan.EnsureComponent<ActiveRadioComponent>(receiver);
            radio.Channels.Add(SharedChatSystem.CommonChannel);
            var probe = SEntMan.EnsureComponent<CMURadioEmoteProbeComponent>(receiver);

            chat.TrySendInGameICMessage(
                speaker,
                ";*crackles to life. \"Can anyone hear me?\"",
                InGameICChatType.Speak,
                ChatTransmitRange.Normal);

            Assert.That(probe.Wrapped, Has.Count.EqualTo(1), "The emote must go out over the net once.");
            var line = probe.Wrapped[0];
            Assert.Multiple(() =>
            {
                Assert.That(line, Does.Contain("Smith"));
                Assert.That(line, Does.Contain("crackles to life."));
                Assert.That(line, Does.Contain("Can anyone hear me?"));
                Assert.That(line, Does.Not.Contain("says,"), "A radio emote must not read as speech.");
                Assert.That(line, Does.Not.Contain("*crackles"), "The emote prefix must not reach the net.");
                // ordinal: culture comparison treats the invisible marker as matching anywhere
                Assert.That(line.IndexOf(CMURadioEmote.Marker), Is.EqualTo(-1), "The marker must stay out of the shown line.");
            });

            // ordinary radio speech still reads as speech
            probe.Wrapped.Clear();
            chat.TrySendInGameICMessage(speaker, ";Radio check.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            Assert.That(probe.Wrapped, Has.Count.EqualTo(1));
            Assert.That(probe.Wrapped[0], Does.Match("[\"“]Radio check\\.[\"”]")); // RuMC edit

            var job = SProtoMan.Index<JobPrototype>("AU14JobGOVFOROfficerIntel");
            SEntMan.AddComponents(speaker, job.RoundComponents);
            var cover = SEntMan.GetComponent<CMUUndercoverIdentityComponent>(speaker);
            probe.Wrapped.Clear();
            probe.Senders.Clear(); // RuMC edit
            chat.TrySendInGameICMessage(speaker, ";Radio check.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            Assert.That(probe.Senders.Single(), Does.Contain("(IO) Smith")); // RuMC edit: no sender in text
            cover.Undercover = true;
            probe.Wrapped.Clear();
            probe.Senders.Clear(); // RuMC edit
            chat.TrySendInGameICMessage(speaker, ";Radio check.", InGameICChatType.Speak, ChatTransmitRange.Normal);
            Assert.That(probe.Senders.Single(), Does.Contain("Smith").And.Not.Contain("(IO)")); // RuMC edit

            SEntMan.DeleteEntity(speaker);
            SEntMan.DeleteEntity(receiver);
        });
    }
}

[RegisterComponent]
public sealed partial class CMURadioEmoteProbeComponent : Component
{
    public readonly List<string> Wrapped = new();
    public readonly List<string?> Senders = new(); // RuMC edit
}

public sealed class CMURadioEmoteProbeSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMURadioEmoteProbeComponent, RadioReceiveEvent>(OnReceive);
    }

    private static void OnReceive(Entity<CMURadioEmoteProbeComponent> ent, ref RadioReceiveEvent args)
    {
        ent.Comp.Wrapped.Add(args.ChatMsg.Message.WrappedMessage);
        ent.Comp.Senders.Add(args.ChatMsg.Message.Display?.SenderName); // RuMC edit
    }
}

#pragma warning restore RA0002
