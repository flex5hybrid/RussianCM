using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;

namespace Content.IntegrationTests.CMU14.Construction;

[TestFixture]
public sealed class CMUPlatformRepairTest : InteractionTest
{
    [TestCase("RMCPlatformStrataStairAlt", 90, "RMCPlatformStrataBroken")]
    [TestCase("RMCPlatformHybrisaThreeCorner", 150, "CMPlatformBroken")]
    public async Task WeldingRestoresOriginalPiece(string original, int damage, string wreck)
    {
        await SpawnTarget(original);
        var platform = STarget!.Value;
        var facing = Direction.East.ToAngle();
        await Server.WaitPost(() =>
        {
            SEntMan.System<SharedTransformSystem>().SetLocalRotation(platform, facing);
            SEntMan.System<DamageableSystem>().TryChangeDamage(platform,
                new DamageSpecifier { DamageDict = { ["Blunt"] = damage } }, true);
        });

        await CheckTargetChange();
        AssertPrototype(wreck);
        var broken = Target;
        await InteractUsing("CMWelder");
        AssertDeleted(broken);

        await Server.WaitAssertion(() =>
        {
            var maps = SEntMan.System<SharedMapSystem>();
            var restored = maps.GetAnchoredEntities(MapData.Grid, SEntMan.GetCoordinates(TargetCoords))
                .Single(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == original);
            Assert.That(SEntMan.GetComponent<TransformComponent>(restored).LocalRotation, Is.EqualTo(facing));
            Assert.That(SEntMan.System<DamageableSystem>().GetTotalDamage(restored).Float(), Is.Zero);
        });
    }
}
