using Content.Shared._RuMC14.Cassette;
using Content.Shared.Hands;
using Content.Shared._RMC14.Cassette;
using Robust.Shared.Map;

namespace Content.IntegrationTests._RuMC14.Cassette;

[TestFixture]
public sealed class RuMCDynamicCassettePrototypeTest
{
    [Test]
    public async Task CustomTapeAndPortableSpeakerHaveRequiredComponents()
    {
        var (server, _) = await PoolManager.GenerateServer(new PoolSettings(), TestContext.Out);

        try
        {
            await server.WaitAssertion(() =>
            {
                var entities = server.EntMan;
                var originalCustomTape = entities.SpawnEntity("RMCCassetteTapeCustom", MapCoordinates.Nullspace);
                Assert.That(entities.HasComponent<RuMCDynamicCassetteComponent>(originalCustomTape), Is.False,
                    "The original custom cassette must keep its client-local behavior.");

                var tape = entities.SpawnEntity("RuMCCassetteTapeCustomRitoka", MapCoordinates.Nullspace);
                var dynamicCassette = entities.GetComponent<RuMCDynamicCassetteComponent>(tape);
                var cassetteTape = entities.GetComponent<CassetteTapeComponent>(tape);
                Assert.Multiple(() =>
                {
                    Assert.That(dynamicCassette.MaxTracks, Is.EqualTo(RuMCDynamicCassetteLimits.MaxTracksPerCassette));
                    Assert.That(dynamicCassette.Tracks, Is.Empty);
                    Assert.That(dynamicCassette.Titles, Is.Empty);
                    Assert.That(cassetteTape.Songs, Is.Empty);
                });

                var firstOwner = entities.SpawnEntity("CMMobHuman", MapCoordinates.Nullspace);
                var secondOwner = entities.SpawnEntity("CMMobHuman", MapCoordinates.Nullspace);
                entities.System<MetaDataSystem>().SetEntityName(firstOwner, "Жиган Пруселов");
                entities.System<MetaDataSystem>().SetEntityName(secondOwner, "Другой Владелец");

                var firstPickup = new GotEquippedHandEvent(firstOwner, tape, default!);
                entities.EventBus.RaiseLocalEvent(tape, firstPickup);
                var nameAfterFirstPickup = entities.GetComponent<MetaDataComponent>(tape).EntityName;

                var secondPickup = new GotEquippedHandEvent(secondOwner, tape, default!);
                entities.EventBus.RaiseLocalEvent(tape, secondPickup);

                Assert.Multiple(() =>
                {
                    Assert.That(dynamicCassette.OwnerName, Is.EqualTo("Жиган Пруселов"));
                    Assert.That(nameAfterFirstPickup, Does.Contain("Жиган Пруселов"));
                    Assert.That(entities.GetComponent<MetaDataComponent>(tape).EntityName,
                        Is.EqualTo(nameAfterFirstPickup));
                });

                var speaker = entities.SpawnEntity("RuMCCassetteSpeakerPortable", MapCoordinates.Nullspace);
                Assert.Multiple(() =>
                {
                    Assert.That(entities.HasComponent<CassettePlayerComponent>(speaker), Is.True);
                    Assert.That(entities.HasComponent<RuMCPublicCassettePlayerComponent>(speaker), Is.True);
                    Assert.That(entities.HasComponent<Content.Shared.Clothing.Components.ClothingComponent>(speaker), Is.False,
                        "The boombox must be usable in the world instead of being worn in an equipment slot.");
                });
            });
        }
        finally
        {
            server.Dispose();
        }
    }
}
