#nullable enable
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Camera;
using Content.Shared.CCVar;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Camera;

/// <summary>
/// <see cref="CCVars.CMUClientEyeUpdateViewedOnly"/>: with the flag on, the client recomputes the eye offset of the
/// local player only and skips eyes nobody views; with it off, every eye is recomputed every tick as before.
/// </summary>
[TestFixture]
public sealed class CMUClientEyeViewedOnlyTest : InteractionTest
{
    protected override string PlayerPrototype => "CMUClientEyeTestMob";

    [TestPrototypes]
    private const string Prototypes = @"
- type: entity
  parent: InteractionTestMob
  id: CMUClientEyeTestMob
  components:
  - type: Eye
  - type: ContentEye
  - type: CMUEyeUpdateProbe
";

    [Test]
    [TestCase(false)]
    [TestCase(true)]
    public async Task OnlyViewedEyeIsRecomputed(bool viewedOnly)
    {
        var other = await SpawnTarget("CMUClientEyeTestMob");
        await RunTicks(5);
        var cOther = ToClient(other);

        await Client.WaitPost(() =>
        {
            _ = Client.System<CMUEyeUpdateProbeSystem>();
            Client.CfgMan.SetCVar(CCVars.CMUClientEyeUpdateViewedOnly, viewedOnly);
            CEntMan.GetComponent<CMUEyeUpdateProbeComponent>(CPlayer).OffsetRequests = 0;
            CEntMan.GetComponent<CMUEyeUpdateProbeComponent>(cOther).OffsetRequests = 0;
        });

        try
        {
            await RunTicks(10);

            await Client.WaitAssertion(() =>
            {
                var local = CEntMan.GetComponent<CMUEyeUpdateProbeComponent>(CPlayer).OffsetRequests;
                var remote = CEntMan.GetComponent<CMUEyeUpdateProbeComponent>(cOther).OffsetRequests;

                Assert.That(local, Is.GreaterThan(0), "the local player's eye must always be recomputed");
                if (viewedOnly)
                    Assert.That(remote, Is.Zero, "with the flag on, an eye nobody views is not recomputed");
                else
                    Assert.That(remote, Is.GreaterThan(0), "with the flag off, every eye is recomputed");
            });
        }
        finally
        {
            await Client.WaitPost(() => Client.CfgMan.SetCVar(CCVars.CMUClientEyeUpdateViewedOnly, false));
        }
    }
}

[RegisterComponent]
public sealed partial class CMUEyeUpdateProbeComponent : Component
{
    public int OffsetRequests;
}

public sealed class CMUEyeUpdateProbeSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CMUEyeUpdateProbeComponent, GetEyeOffsetAttemptEvent>(OnAttempt);
    }

    private static void OnAttempt(Entity<CMUEyeUpdateProbeComponent> ent, ref GetEyeOffsetAttemptEvent args)
    {
        ent.Comp.OffsetRequests++;
    }
}
