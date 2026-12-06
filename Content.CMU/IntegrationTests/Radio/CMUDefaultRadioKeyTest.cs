using Content.Server.Station.Systems;
using Content.Shared._RMC14.Marines.Squads;
using Content.Shared.Chat;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Roles;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.CMU14.Radio;

// :h is the headset default key. UNISC spawns with its net keyed in, so :h must reach it,
// and a speaker without a headset must stay off it
[TestFixture]
public sealed class CMUDefaultRadioKeyTest
{
    private static readonly ProtoId<JobPrototype> Rifleman = "AU14JobUNISCRifleman";

    [Test]
    public async Task FreshGovforHeadsetUsesTheWearersAssignedSquad()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var marine = entities.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var bravo = entities.SpawnAtPosition("SquadGovforBravo", map.GridCoords);
            server.System<SquadSystem>().AssignSquad(marine, bravo, null);

            var spare = entities.SpawnAtPosition("AU14HeadsetGovforMarine", map.GridCoords);
            Assert.That(server.System<InventorySystem>().TryEquip(marine, spare, "ears"), Is.True);
            Assert.That(server.System<SharedChatSystem>().TryProcessRadioMessage(marine, ":h radio check", out _, out var channel), Is.True);
            Assert.That(channel?.ID, Is.EqualTo("radioGovforBravo"));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("AU14JobGOVFOROfficerIntel", "radioGovforIntel")]
    [TestCase("AU14JobOPFOROfficerIntel", "radioOpforIntel")]
    public async Task IntelligenceOfficerCanTransmitAndReceiveWithIssuedEarpiece(string job, string intel)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var officer = server.System<StationSpawningSystem>().SpawnPlayerMob(map.GridCoords, job, new HumanoidCharacterProfile(), station: null);
            var entities = server.EntMan;
            ProtoId<RadioChannelPrototype> channel = intel;
            Assert.That(entities.GetComponent<IntrinsicRadioTransmitterComponent>(officer).Channels.Contains(channel), Is.True);
            Assert.That(entities.HasComponent<IntrinsicRadioReceiverComponent>(officer), Is.True);
            Assert.That(entities.GetComponent<ActiveRadioComponent>(officer).Channels.Contains(channel), Is.True);
            Assert.That(server.System<SharedChatSystem>().TryProcessRadioMessage(officer, ":h radio check", out _, out var selected), Is.True);
            Assert.That(selected?.ID, Is.EqualTo(intel));

            Assert.That(server.System<InventorySystem>().TryUnequip(officer, "ears"), Is.True);
            Assert.That(entities.TryGetComponent<ActiveRadioComponent>(officer, out var receiver) && receiver.Channels.Contains(channel), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DefaultKeyFollowsTheWornHeadset()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var chat = server.System<SharedChatSystem>();
            var inventory = server.System<InventorySystem>();

            var unisc = server.System<StationSpawningSystem>().SpawnPlayerMob(map.GridCoords, Rifleman, new HumanoidCharacterProfile(), station: null);
            Assert.That(inventory.TryGetSlotEntity(unisc, "ears", out var headset), Is.True);
            Assert.That(entities.GetComponent<EncryptionKeyHolderComponent>(headset.Value).Channels, Does.Contain("UNISOF"));
            Assert.That(chat.TryProcessRadioMessage(unisc, ":h radio check", out _, out var channel), Is.True);
            Assert.That(channel?.ID, Is.EqualTo("UNISOF"));

            var bare = entities.SpawnAtPosition("CMMobHuman", map.GridCoords);
            Assert.That(chat.TryProcessRadioMessage(bare, ":h radio check", out _, out channel), Is.True);
            Assert.That(channel?.ID, Is.Not.EqualTo("UNISOF"));
        });
        await pair.CleanReturnAsync();
    }
}
