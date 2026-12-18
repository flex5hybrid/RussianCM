using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Chat;
using Content.Shared.CMU14.Chat.CommandSpeech;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared._RMC14.Megaphone;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Storage;
using Content.Shared.CMU14.Intel;
using Content.Shared.Inventory;
using Content.Shared.NPC.Systems;
using Content.Shared.Roles;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.CMU14.Roles;

public sealed class CMUUndercoverIdentityTest : GameTest
{
    [Test]
    public async Task AllThreeInfiltratorCardsTakeTheFirstOwnersName()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var officer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var other = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            const string name = "Alex Rivers";
            Server.System<MetaDataSystem>().SetEntityName(officer, name);
            var bundle = SSpawnAtPosition("AU14InfiltratorApparelBundle", map.GridCoords);
            var cards = SEntMan.GetComponent<StorageComponent>(bundle).Container.ContainedEntities
                .Where(uid => SEntMan.HasComponent<IdCardComponent>(uid)).ToArray();
            Assert.That(cards, Has.Length.EqualTo(3));
            foreach (var uid in cards)
            {
                SEntMan.EventBus.RaiseLocalEvent(uid, new UseInHandEvent(officer));
                SEntMan.EventBus.RaiseLocalEvent(uid, new UseInHandEvent(other));
                var card = SEntMan.GetComponent<IdCardComponent>(uid);
                Assert.That(card.FullName, Is.EqualTo(name));
                Assert.That(card.OriginalOwner, Is.EqualTo(officer));
            }
        });
    }

    [Test]
    public async Task OnlyWornTitlesAppearOnExamine()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var wearer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var inventory = Server.System<InventorySystem>();
            var examine = Server.System<IdExaminableSystem>();
            var card = SSpawnAtPosition("AU14IDCardMobGoon", map.GridCoords);
            Assert.That(inventory.TryEquip(wearer, card, "id"), Is.True);
            // RuMC edit start
            var colonist = Loc.GetString("au14-job-name-civiliancolonist");
            Assert.That(SEntMan.GetComponent<IdCardComponent>(card).LocalizedJobTitle, Is.EqualTo(colonist));
            var baseline = examine.GetInfo(wearer);
            Assert.That(baseline, Does.Contain(colonist));
            // RuMC edit end

            var armband = SSpawnAtPosition("RMCCLFArmband", map.GridCoords);
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(wearer, armband), Is.True);
            Assert.That(examine.GetInfo(wearer), Is.EqualTo(baseline));
            var uniform = SSpawnAtPosition("CMJumpsuitColonist", map.GridCoords);
            Assert.That(inventory.TryEquip(wearer, uniform, "jumpsuit"), Is.True);
            var spare = SSpawnAtPosition("AU14IDCardCLFFakeJournalist", map.GridCoords);
            Assert.That(inventory.TryEquip(wearer, spare, "pocket1"), Is.True);
            Assert.That(examine.GetInfo(wearer), Is.EqualTo(baseline));
        });
    }

    [Test]
    public async Task OfficerCanConcealAndRestoreMilitaryIdentity()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var officer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var observer = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            var job = SProtoMan.Index<JobPrototype>("AU14JobGOVFOROfficerIntel");
            SEntMan.AddComponents(officer, job.RoundComponents);
            var squads = Server.System<SquadSystem>();
            var squad = SSpawnAtPosition("SquadGovforIntel", map.GridCoords);
            squads.AssignSquad(officer, squad, job.ID);
            const string faction = "GOVFOR";
            Server.System<NpcFactionSystem>().AddFaction(officer, faction);
            var id = SSpawnAtPosition("AU14IDCardGOVFOROfficerIntel", map.GridCoords);
            Assert.That(Server.System<InventorySystem>().TryEquip(officer, id, "id"), Is.True);

            var examine = Server.System<IdExaminableSystem>();
            var onDuty = examine.GetInfo(officer);
            Assert.That(onDuty, Is.Not.Null.And.Not.Empty);
            Assert.That(onDuty, Does.Not.Contain(Loc.GetString("au14-department-govforces"))); // RuMC edit
            // RMC-14/RMC-14#10523: command speech starts off and is toggled with an action
            Assert.That(SEntMan.GetSpeechBubbleStyle(officer), Is.Null);
            Server.System<CommandSpeechSystem>().SetCommandSpeech(officer, true);
            Assert.That(SEntMan.GetSpeechBubbleStyle(officer), Is.EqualTo("commanderSpeech"));
            Assert.That(squads.TryGetSquadMemberColor(officer, out var originalColor), Is.True);

            var verbs = Server.System<SharedVerbSystem>();
            var goUndercover = Loc.GetString("cmu-identity-go-undercover");
            Assert.That(verbs.GetLocalVerbs(officer, observer, typeof(Verb)).Any(v => v.Text == goUndercover), Is.False);
            void UseSelfVerb(string text)
            {
                var verb = verbs.GetLocalVerbs(officer, officer, typeof(Verb)).Single(v => v.Text == text);
                verbs.ExecuteVerb(verb, officer, officer);
            }

            UseSelfVerb(goUndercover);
            Assert.That(SEntMan.IsUndercover(officer), Is.True);
            Assert.That(examine.GetInfo(officer), Is.EqualTo(onDuty));
            Assert.That(squads.TryGetSquadMemberColor(officer, out _), Is.False);
            Assert.That(SEntMan.GetSpeechBubbleStyle(officer), Is.Null);
            SEntMan.EnsureComponent<RMCMegaphoneUserComponent>(officer);
            Assert.That(SEntMan.GetSpeechBubbleStyle(officer), Is.EqualTo("megaphoneSpeech"));
            SEntMan.RemoveComponent<RMCMegaphoneUserComponent>(officer);
            Assert.That(SEntMan.GetSpeechBubbleStyle(officer), Is.Null);

            UseSelfVerb(Loc.GetString("cmu-identity-end-cover"));
            Assert.That(examine.GetInfo(officer), Is.EqualTo(onDuty));
            Assert.That(SEntMan.GetSpeechBubbleStyle(officer), Is.EqualTo("commanderSpeech"));
            Assert.That(squads.TryGetSquadMemberColor(officer, out var restoredColor), Is.True);
            Assert.That(restoredColor, Is.EqualTo(originalColor));
        });
    }
}
