using Content.IntegrationTests.Fixtures;
using Content.Server.Chat.Systems;
using Content.Server.CMU14.Radio;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Chat;

[TestFixture]
public sealed class CMUSpeechToneTest : GameTest
{
    [Test]
    public async Task ToneTagIsStrippedAndRecapitalized()
    {
        await Server.WaitAssertion(() =>
        {
            var chat = Server.System<ChatSystem>();

            var message = "|quietly| hold on.";
            Assert.That(chat.CMUExtractSpeechTone(ref message), Is.EqualTo("quietly"));
            Assert.That(message, Is.EqualTo("Hold on."));

            message = "|[color=red]through   gritted teeth[/color]|I'm fine.";
            Assert.That(chat.CMUExtractSpeechTone(ref message), Is.EqualTo("through gritted teeth"));
            Assert.That(message, Is.EqualTo("I'm fine."));

            message = "Pipes | and bars | in the middle.";
            Assert.That(chat.CMUExtractSpeechTone(ref message), Is.Null);
            Assert.That(message, Is.EqualTo("Pipes | and bars | in the middle."));

            var tooLong = $"|{new string('a', ChatSystem.CMUSpeechToneMaxLength + 1)}| Hi.";
            message = tooLong;
            Assert.That(chat.CMUExtractSpeechTone(ref message), Is.Null);
            Assert.That(message, Is.EqualTo(tooLong));
        });
    }

    [Test]
    public void RadioEmoteOnlyTouchesQuotedSpeech()
    {
        const string body = "crackles to life. \"Can anyone hear me?\" Static.";
        var marked = CMURadioEmote.Mark(body);

        Assert.That(CMURadioEmote.TryGetBody(marked, out var parsed), Is.True);
        Assert.That(parsed, Is.EqualTo(body));
        Assert.That(CMURadioEmote.TryGetBody(body, out _), Is.False);
        Assert.That(CMURadioEmote.Strip(marked), Is.EqualTo(body));

        Assert.That(CMURadioEmote.SpokenParts(body), Is.EqualTo(new[] { "Can anyone hear me?" }));
        Assert.That(CMURadioEmote.MapSpeech(body, said => said.ToUpperInvariant()),
            Is.EqualTo("crackles to life. \"CAN ANYONE HEAR ME?\" Static."));
        Assert.That(CMURadioEmote.MapSpeech(body, _ => string.Empty),
            Is.EqualTo("crackles to life. \"...\" Static."));
    }

    [Test]
    public async Task PunctuationPicksTheVerb()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var chat = Server.System<ChatSystem>();
            var human = SEntMan.SpawnEntity("CMMobHuman", map.GridCoords);

            Assert.That(chat.GetSpeechVerb(human, "Who moved my rifle?!").ID, Is.EqualTo("CMUDemand"));
            Assert.That(chat.GetSpeechVerb(human, "Who moved my rifle!?").ID, Is.EqualTo("CMUDemand"));
            Assert.That(chat.GetSpeechVerb(human, "Home on the range~").ID, Is.EqualTo("CMUSing"));
            Assert.That(chat.GetSpeechVerb(human, "Get down!!").ID, Is.EqualTo("DefaultExclamationStrong"));
            Assert.That(chat.GetSpeechVerb(human, "Get down?").ID, Is.EqualTo("DefaultQuestion"));
        });
    }
}
