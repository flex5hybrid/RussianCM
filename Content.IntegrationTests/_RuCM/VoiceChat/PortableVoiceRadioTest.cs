using Content.Server.Radio.EntitySystems;
using Content.Shared._RMC14.UniformAccessories;
using Content.Shared.CMU14.Radio;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Radio.Components;
using Robust.Shared.Map;

namespace Content.IntegrationTests._RuCM.VoiceChat;

[TestFixture]
public sealed class PortableVoiceRadioTest
{
    [Test]
    public async Task WorkingJoeCanTransmitOnlyOnAssignedChannels()
    {
        await WithServer((entities, coordinates) =>
        {
            var joe = entities.SpawnEntity("AU14MobWorkingJoeColony", coordinates);
            var paths = entities.System<RadioSystem>();
            Assert.That(paths.TryGetVoiceRadio(joe, "", out var device, out var initial), Is.True);
            Assert.That(device, Is.EqualTo(joe));
            Assert.That(initial.ID, Is.EqualTo("radioAI"));
            Assert.That(paths.TryGetVoiceRadio(joe, "Colony", out _, out var colony), Is.True);
            Assert.That(colony.ID, Is.EqualTo("Colony"));
            Assert.That(paths.TryGetVoiceRadio(joe, "radioGovforCommand", out _, out _), Is.False);
            entities.DeleteEntity(joe);
        });
    }

    [Test]
    public async Task MissingHeadsetReferenceDoesNotInterruptRadioLookup()
    {
        await WithServer((entities, coordinates) =>
        {
            var owner = entities.SpawnEntity("CMMobHuman", coordinates);
            var radios = entities.System<CMUVoiceRadioSystem>();
            var worn = entities.EnsureComponent<WearingHeadsetComponent>(owner);
            worn.Headset = EntityUid.Invalid;
            Assert.That(radios.TryGetRadio(owner, out _), Is.False);
            Assert.That(radios.CanControl(owner, worn.Headset), Is.False);

            var removed = entities.SpawnEntity("CMRadioHandheld", coordinates);
            entities.DeleteEntity(removed);
            worn.Headset = removed;
            Assert.That(radios.TryGetRadio(owner, out _), Is.False);
            Assert.That(radios.CanControl(owner, removed), Is.False);
            entities.DeleteEntity(owner);
        });
    }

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
            var headsets = entities.System<HeadsetSystem>();
            var radios = entities.System<Content.Shared._RuCM.VoiceChat.PortableRadioSystem>();
            var paths = entities.System<RadioSystem>();

            Assert.That(inventory.TryEquip(owner, armor, "outerClothing", silent: true, force: true), Is.True);
            Assert.That(inventory.TryEquip(owner, portable, "ears", silent: true, force: true), Is.True);
            headsets.IssuePersonalRadio(owner);
            Assert.That(radios.TryGetActiveRadio(owner, out var radio), Is.True);
            Assert.That(radios.GetMountedRadio(armor), Is.EqualTo(radio));
            Assert.That(radio, Is.Not.EqualTo(portable));
            Assert.That(paths.TryGetVoiceRadio(owner, "", out _, out var initial), Is.True);
            Assert.That(initial.ID, Is.EqualTo("radioGovforCommand"));
            Assert.That(radios.SelectChannel(radio, "radioGovforIntel"), Is.True);
            Assert.That(radios.SelectChannel(radio, "radioOpforCommand"), Is.False);
            Assert.That(paths.TryGetVoiceReceiver(owner, "radioGovforIntel", out _), Is.True);

            entities.DeleteEntity(owner);
        });
    }

    [Test]
    public async Task ControlsOpenOnTheRadioAndRequirePossession()
    {
        await WithServer((entities, coordinates) =>
        {
            var owner = entities.SpawnEntity("CMMobHuman", coordinates);
            var stranger = entities.SpawnEntity("CMMobHuman", coordinates);
            var armor = entities.SpawnEntity("CMArmorM3Medium", coordinates);
            var mounted = entities.SpawnEntity("RMCRadioHandheldColony", coordinates);
            var handheld = entities.SpawnEntity("CMRadioHandheld", coordinates);
            var inventory = entities.System<InventorySystem>();
            var clips = entities.System<SharedUniformAccessorySystem>();
            var hands = entities.System<SharedHandsSystem>();
            var radios = entities.System<CMUVoiceRadioSystem>();
            var ui = entities.System<SharedUserInterfaceSystem>();
            const CMUVoiceRadioUiKey key = CMUVoiceRadioUiKey.Key;

            Assert.That(inventory.TryEquip(owner, armor, "outerClothing", silent: true, force: true), Is.True);
            Assert.That(clips.TryInsertUniformAccessory(mounted, armor, owner), Is.True);
            Assert.That(hands.TryPickupAnyHand(owner, handheld), Is.True);
            Assert.That(radios.TryGetRadio(owner, out var active), Is.True);
            Assert.That(active.Owner, Is.EqualTo(handheld));

            Assert.That(ui.HasUi(mounted, key), Is.True);
            Assert.That(ui.TryOpenUi(mounted, key, stranger), Is.False);
            Assert.That(ui.TryOpenUi(mounted, key, owner), Is.True);

            var use = new UseInHandEvent(owner);
            entities.EventBus.RaiseLocalEvent(handheld, use, true);
            Assert.That(use.Handled, Is.True);
            Assert.That(ui.IsUiOpen(handheld, key, owner), Is.True);

            ui.RaiseUiMessage(mounted, key, new CMUVoiceRadioBuiMessage("Colony") { Actor = owner });
            Assert.That(radios.TryGetMountedRadio(armor, out var attached), Is.True);
            Assert.That(radios.TryGetChannel(attached, out var tuned), Is.True);
            Assert.That(tuned.ID, Is.EqualTo("Colony"));
            Assert.That(radios.TryGetChannel(active, out var handheldChannel), Is.True);
            Assert.That(handheldChannel.ID, Is.EqualTo("Handheld"));

            Assert.That(inventory.TryUnequip(owner, "outerClothing", silent: true, force: true), Is.True);
            ui.RaiseUiMessage(mounted, key, new CMUVoiceRadioBuiMessage(null) { Actor = owner });
            Assert.That(radios.IsPowered(attached), Is.True);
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
