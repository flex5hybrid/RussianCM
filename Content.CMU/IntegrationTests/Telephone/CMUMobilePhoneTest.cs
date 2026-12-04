using Content.Client.UserInterface.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.CMU14.Telephone;
using Content.Shared.Verbs;
using Robust.Client.UserInterface.Controls;

namespace Content.IntegrationTests.CMU14.Telephone;

public sealed class CMUMobilePhoneTest : InteractionTest
{
    [Test]
    public async Task RenameFromContextMenuWithoutTool()
    {
        var phone = await Spawn("CMUMobilePhone", TargetCoords);
        await Server.WaitPost(() =>
        {
            var verbs = Server.System<SharedVerbSystem>();
            var rename = verbs.GetLocalVerbs(ToServer(phone), SPlayer, typeof(Verb))
                .Single(verb => verb.Text == Loc.GetString("cmu-mobile-phone-rename-verb"));
            verbs.ExecuteVerb(rename, SPlayer, ToServer(phone));
        });
        await RunTicks(5);

        await Client.WaitPost(() =>
        {
            var dialog = GetWindow<DialogWindow>();
            GetControlFromChildren<LineEdit>(dialog, recursive: true).Text = "  Dispatch  ";
        });
        await ClickControl<DialogWindow>("OkButton");
        await RunTicks(5);

        await Server.WaitAssertion(() => Assert.That(Comp<CMUMobilePhoneComponent>(phone).OwnerName, Is.EqualTo("Dispatch")));
        await Client.WaitAssertion(() => Assert.That(CEntMan.GetComponent<MetaDataComponent>(CEntMan.GetEntity(phone)).EntityName,
            Is.EqualTo(Loc.GetString("cmu-mobile-phone-name", ("owner", "Dispatch")))));
    }
}
