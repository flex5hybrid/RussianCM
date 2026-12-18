using Content.Server.CMU14.Paper;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.Verbs;

namespace Content.IntegrationTests.CMU14.Paper;

[TestFixture]
public sealed class CMUPaperRenameTest
{
    [Test]
    public async Task RenameRequiresPenAtSubmissionAndReplicatesTitle()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var player = pair.Player!;
        var originalActor = player.AttachedEntity;
        NetEntity paperNet = default;

        try
        {
            await server.WaitAssertion(() =>
            {
                var user = entities.SpawnAtPosition("CMMobHuman", map.GridCoords);
                var paper = entities.SpawnAtPosition("CMPaperJudgement", map.GridCoords);
                var pen = entities.SpawnAtPosition("CMPen", map.GridCoords);
                var hands = server.System<SharedHandsSystem>();
                var rename = server.System<CMUPaperRenameSystem>();
                var metadata = entities.GetComponent<MetaDataComponent>(paper);
                var sheet = entities.GetComponent<PaperComponent>(paper);
                var originalTitle = metadata.EntityName;
                var originalText = sheet.Content;
                paperNet = entities.GetNetEntity(paper);
                server.PlayerMan.SetAttachedEntity(player, user);

                bool OffersRename() => server.System<SharedVerbSystem>()
                    .GetLocalVerbs(paper, user, typeof(InteractionVerb))
                    .Any(verb => verb.Text == Loc.GetString("cmu-paper-rename"));

                Assert.That(OffersRename(), Is.False);
                Assert.That(hands.TryPickupAnyHand(user, pen), Is.True);
                Assert.That(OffersRename(), Is.True);
                Assert.That(hands.TryDrop(user, pen), Is.True);
                rename.TryRename(paper, user, "Dropped pen");
                Assert.That(metadata.EntityName, Is.EqualTo(originalTitle));

                Assert.That(hands.TryPickupAnyHand(user, pen), Is.True);
                rename.TryRename(paper, user, "  Duty roster  ");
                Assert.That(metadata.EntityName, Is.EqualTo("Duty roster"));
                Assert.That(sheet.Content, Is.EqualTo(originalText));

                rename.TryRename(paper, user, "  ");
                Assert.That(metadata.EntityName, Is.EqualTo("Duty roster"));
                server.System<PaperSystem>().TryStamp((paper, sheet), new StampDisplayInfo
                {
                    StampedName = "Approved",
                    StampedColor = Color.Green,
                }, "paper_stamp-approve");
                Assert.That(OffersRename(), Is.False);
                rename.TryRename(paper, user, "After stamping");
                Assert.That(metadata.EntityName, Is.EqualTo("Duty roster"));
            });

            await pair.RunUntilSynced();
            await pair.Client.WaitAssertion(() =>
            {
                var client = pair.Client.EntMan;
                var paper = client.GetEntity(paperNet);
                Assert.That(client.GetComponent<MetaDataComponent>(paper).EntityName, Is.EqualTo("Duty roster"));
            });
        }
        finally
        {
            await server.WaitPost(() => server.PlayerMan.SetAttachedEntity(player, originalActor));
            await pair.CleanReturnAsync();
        }
    }
}
