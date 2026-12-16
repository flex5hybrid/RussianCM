using Content.IntegrationTests.Fixtures;
using Content.Server.CMU14.Requisitions;
using Content.Shared._RMC14.Requisitions.Components;
using Content.Shared.CMU14.Requisitions;
using Content.Shared.CMU14.Threats.Mobs.CLF;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Labels.EntitySystems;
using Content.Shared.Paper;
using Content.Shared.Roles;
using Robust.Shared.Containers;

namespace Content.IntegrationTests.CMU.Requisitions;

public sealed class CMUColonyMailIdentityTest : GameTest
{
    public override PoolSettings PoolSettings => new() { Connected = true, Dirty = true };

    [Test]
    public async Task OnlyTheRecipientCanOpenMailAndTheAttachedReceiptSurvives()
    {
        var map = await Pair.CreateTestMap();
        EntityUid parcel = default;
        EntityUid receipt = default;
        EntityUid recipient = default;
        EntityUid letter = default;
        await Server.WaitAssertion(() =>
        {
            var other = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            recipient = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            Server.System<MetaDataSystem>().SetEntityName(recipient, "Parcel Recipient");
            parcel = SSpawnAtPosition("WrappedParcel", map.GridCoords);
            var address = SEntMan.AddComponent<CMUColonyMailParcelComponent>(parcel);
            address.Recipient = SComp<MetaDataComponent>(recipient).EntityName;
            receipt = SSpawnAtPosition("CMUColonyMailReceipt", map.GridCoords);
            letter = SSpawnAtPosition("Paper", map.GridCoords);
            var containers = Server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(letter, containers.GetContainer(parcel, "contents")), Is.True);
            Assert.That(containers.Insert(receipt, containers.GetContainer(parcel, LabelSystem.ContainerName)), Is.True);
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(other, parcel), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(parcel, new UseInHandEvent(other));
        });
        await Server.WaitRunTicks(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(parcel), Is.True);
            var containers = Server.System<SharedContainerSystem>();
            Assert.That(containers.TryGetContainingContainer((parcel, null, null), out var hand), Is.True);
            Assert.That(containers.Remove(parcel, hand!, force: true), Is.True);
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(recipient, parcel), Is.True);
            SEntMan.EventBus.RaiseLocalEvent(parcel, new UseInHandEvent(recipient));
        });
        await Server.WaitRunTicks(60);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(parcel), Is.False);
            Assert.That(SEntMan.EntityExists(letter), Is.True);
            Assert.That(SEntMan.EntityExists(receipt), Is.True);
            Assert.That(SComp<TransformComponent>(receipt).MapID, Is.EqualTo(SComp<TransformComponent>(recipient).MapID));
        });
    }

    [Test]
    public async Task MailAndReceiptsUseTheInsurgentsPublicOccupation()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var recipient = SSpawnAtPosition("CMMobHuman", map.GridCoords);
            SEntMan.AddComponent<CLFMemberComponent>(recipient);
            var minds = Server.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind, recipient);
            Server.System<SharedRoleSystem>().MindAddJobRole(mind, jobPrototype: "AU14JobCLFSapper");
            Server.PlayerMan.SetAttachedEntity(ServerSession!, recipient);
            var lift = SEntMan.SpawnEntity(null, map.GridCoords);
            var elevator = SEntMan.AddComponent<RequisitionsElevatorComponent>(lift);
            var crate = SSpawnAtPosition("CMUColonyMailCrateRoundStart", map.GridCoords);
            var delivered = new CMURequisitionsCrateDeliveredEvent((lift, elevator), 0, crate, "mail");
            SEntMan.EventBus.RaiseEvent(EventSource.Local, ref delivered);
            var contents = Server.System<SharedContainerSystem>().GetContainer(crate, "entity_storage").ContainedEntities;
            var receipt = contents.Single(uid => SEntMan.HasComponent<PaperComponent>(uid));
            var parcel = contents.Single(uid => uid != receipt);
            Assert.That(SComp<CMUColonyMailParcelComponent>(parcel).Recipient,
                Is.EqualTo(SComp<MetaDataComponent>(recipient).EntityName));
            // RuMC edit start
            var colonist = Loc.GetString("faction-roster-console-colonist-job");
            var sapper = SProtoMan.Index<JobPrototype>("AU14JobCLFSapper").LocalizedName;
            Assert.That(SComp<MetaDataComponent>(parcel).EntityDescription, Does.Contain(colonist));
            Assert.That(SComp<PaperComponent>(receipt).Content, Does.Contain(colonist));
            Assert.That(SComp<MetaDataComponent>(parcel).EntityDescription, Does.Not.Contain(sapper));
            Assert.That(SComp<PaperComponent>(receipt).Content, Does.Not.Contain(sapper));
            // RuMC edit end
        });
    }
}
