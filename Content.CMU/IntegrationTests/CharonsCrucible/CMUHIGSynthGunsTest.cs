using Content.Server.Mind;
using Content.Shared._RMC14.Synth;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.CharonsCrucible;

/// <summary>
/// The HIG are antagonists, and antagonist synths may fire guns; every HIG Support Synthetic job is the exception.
/// </summary>
[TestFixture]
public sealed class CMUHIGSynthGunsTest
{
    [TestCase("CMUJobLasalleHIGSupportSynthetic", false)]
    [TestCase("CMUJobLasalleVigilanceHIGSupportSynthetic", false)]
    [TestCase("CMUJobLasalleHIGGenericSupportSynthetic", false)]
    [TestCase("CMUJobLasalleVigilanceHIGOperator", true)] // any other antagonist synth still gets guns
    public async Task HIGSupportSyntheticNeverFiresGuns(string job, bool guns)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var minds = entities.System<MindSystem>();
            var synth = entities.SpawnEntity("CMMobHuman", map.GridCoords);
            // the job's round components, as when it is taken (the Synth among them)
            var jobProto = server.ProtoMan.Index<JobPrototype>(job);
            entities.AddComponents(synth, jobProto.RoundComponents);
            var synthComp = entities.EnsureComponent<SynthComponent>(synth);

            var mind = minds.CreateMind(null, "HIG");
            minds.TransferTo(mind, synth);
            entities.System<SharedRoleSystem>().MindAddRole(mind, "MindRoleCMULasalleHIG");

            Assert.That(synthComp.CanUseGuns, Is.EqualTo(guns));
        });
        await pair.CleanReturnAsync();
    }
}
