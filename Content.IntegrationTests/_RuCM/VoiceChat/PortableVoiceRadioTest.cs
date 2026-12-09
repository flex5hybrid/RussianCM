using Content.Server.Radio.EntitySystems;
using Content.Shared._RMC14.UniformAccessories;
using Content.Shared.CMU14.Radio;
using Robust.Shared.Map;

namespace Content.IntegrationTests._RuCM.VoiceChat;

[TestFixture]
public sealed class PortableVoiceRadioTest
{
    [Test]
    public async Task ClippedCivilianRadioUsesOneTunedChannelAndStopsWhenUnequipped()
    {
        await WithServer((entities, coordinates) =>
        {
            var owner = entities.SpawnEntity("CMMobHuman", coordinates);
            var armor = entities.SpawnEntity("CMArmorM3Medium", coordinates);
            var portable = entities.SpawnEntity("RMCRadioHandheldColony", coordinates);
            var inventory = entities.System<InventorySystem>();
            var clips = entities.System<SharedUniformAccessorySystem>();
            var radios = entities.System<CMUVoiceRadioSystem>();
            var paths = entities.System<RadioSystem>();

            Assert.That(inventory.TryEquip(owner, armor, "outerClothing", silent: true, force: true), Is.True);
            Assert.That(clips.TryInsertUniformAccessory(portable, armor, owner), Is.True);
            Assert.That(radios.TryGetRadio(owner, out var radio), Is.True);
            Assert.That(radio.Owner, Is.EqualTo(portable));
            Assert.That(paths.TryGetVoiceRadio(owner, "", out _, out var initial), Is.True);
            Assert.That(initial.ID, Is.EqualTo("ColonyHandheld"));
            Assert.That(radios.SelectChannel(radio, "radioGovforCommand"), Is.False);
            Assert.That(radios.SelectChannel(radio, "Colony"), Is.True);
            Assert.That(paths.TryGetVoiceRadio(owner, "ColonyHandheld", out _, out _), Is.False);
            Assert.That(paths.TryGetVoiceReceiver(owner, "Colony", out _), Is.True);
            Assert.That(paths.TryGetVoiceReceiver(owner, "ColonyHandheld", out _), Is.False);

            radios.TogglePower(radio);
            Assert.That(paths.TryGetVoiceRadio(owner, "Colony", out _, out _), Is.False);
            Assert.That(paths.TryGetVoiceReceiver(owner, "Colony", out _), Is.False);
            radios.TogglePower(radio);
            Assert.That(inventory.TryUnequip(owner, "outerClothing", silent: true, force: true), Is.True);
            Assert.That(radios.TryGetRadio(owner, out _), Is.False);

            entities.DeleteEntity(owner);
            entities.DeleteEntity(armor);
        });
    }

    [Test]
    public async Task ClippedMilitaryRadioKeepsIssuedKeys()
    {
        await WithServer((entities, coordinates) =>
        {
            var owner = entities.SpawnEntity("CMMobHuman", coordinates);
            var armor = entities.SpawnEntity("CMArmorM3Medium", coordinates);
            var portable = entities.SpawnEntity("AU14HeadsetGovforCommand", coordinates);
            var inventory = entities.System<InventorySystem>();
            var clips = entities.System<SharedUniformAccessorySystem>();
            var radios = entities.System<CMUVoiceRadioSystem>();
            var paths = entities.System<RadioSystem>();

            Assert.That(inventory.TryEquip(owner, armor, "outerClothing", silent: true, force: true), Is.True);
            Assert.That(inventory.TryEquip(owner, portable, "ears", silent: true, force: true), Is.True);
            Assert.That(clips.TryInsertUniformAccessory(portable, armor, owner), Is.True);
            Assert.That(radios.TryGetWornRadio(owner, out var radio), Is.True);
            Assert.That(radio.Owner, Is.EqualTo(portable));
            Assert.That(paths.TryGetVoiceRadio(owner, "", out _, out var initial), Is.True);
            Assert.That(initial.ID, Is.EqualTo("radioGovforCommand"));
            Assert.That(radios.SelectChannel(radio, "radioGovforIntel"), Is.True);
            Assert.That(radios.SelectChannel(radio, "radioOpforCommand"), Is.False);
            Assert.That(paths.TryGetVoiceReceiver(owner, "radioGovforIntel", out _), Is.True);

            entities.DeleteEntity(owner);
        });
    }

    private static async Task WithServer(Action<IEntityManager, EntityCoordinates> check)
    {
        // These checks exercise server inventory, radio access and routing with no client rendering.
        var (server, log) = await PoolManager.GenerateServer(new PoolSettings(), TestContext.Out);
        try
        {
            await server.WaitAssertion(() =>
            {
                var map = server.System<SharedMapSystem>().CreateMap(out _);
                check(server.EntMan, new EntityCoordinates(map, 0, 0));
                server.EntMan.DeleteEntity(map);
            });
            Assert.That(log.FailingLogs, Is.Empty);
        }
        finally
        {
            server.Dispose();
        }
    }
}
