using System.Text.RegularExpressions;
using Content.Shared.Access.Components;
using Content.Shared.CMU14.Threats.Mobs.WorkingJoe;
using Content.Shared.Inventory;
using Content.Shared.NPC.Systems;

namespace Content.IntegrationTests.CMU14.Threats.WorkingJoes;

[TestFixture]
public sealed class CMUDanielTest
{
    [Test]
    public async Task DanielSpawnsWithHisIdentityVoiceAndEquipment()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var inventory = server.System<InventorySystem>();
            var factions = server.System<NpcFactionSystem>();
            var daniel = entities.SpawnEntity("CMUMobDaniel", map.GridCoords);

            Assert.That(entities.GetComponent<MetaDataComponent>(daniel).EntityName,
                Does.Match(new Regex("^Даниэль [A-Z]{3}/[0-9]{2}$")));
            Assert.That(factions.IsMember(daniel, "AUWeYu"), Is.True);

            var voice = entities.GetComponent<WorkingJoeVoiceComponent>(daniel);
            Assert.That(voice.VoiceTag, Is.EqualTo("Daniel"));
            Assert.That(voice.SoundPrefix, Is.EqualTo("CMU"));
            Assert.That(voice.DeathSounds, Has.Count.EqualTo(3));

            Assert.That(inventory.TryGetSlotEntity(daniel, "jumpsuit", out var uniform), Is.True);
            Assert.That(entities.GetComponent<MetaDataComponent>(uniform.Value).EntityPrototype?.ID,
                Is.EqualTo("CMUJumpsuitDaniel"));

            Assert.That(inventory.TryGetSlotEntity(daniel, "id", out var card), Is.True);
            Assert.That(entities.GetComponent<MetaDataComponent>(card.Value).EntityPrototype?.ID,
                Is.EqualTo("CMUIDCardDaniel"));
            Assert.That(entities.GetComponent<IdCardComponent>(card.Value).LocalizedJobTitle,
                Is.EqualTo("Даниэль"));
            var access = entities.GetComponent<AccessComponent>(card.Value);
            var joeCard = entities.SpawnEntity("AU14IDCardColonyWorkingJoe", map.GridCoords);
            var joeAccess = entities.GetComponent<AccessComponent>(joeCard);
            Assert.That(access.Tags, Is.EquivalentTo(joeAccess.Tags));
        });

        await pair.CleanReturnAsync();
    }
}
