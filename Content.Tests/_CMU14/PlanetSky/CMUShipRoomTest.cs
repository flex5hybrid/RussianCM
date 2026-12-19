using Content.Client.CMU14.Audio;
using NUnit.Framework;

namespace Content.Tests.CMU14.PlanetSky;

[TestFixture]
public sealed class CMUShipRoomTest
{
    [TestCase("RMCPropPowerTransformer", "gravity_gen_hum")]
    [TestCase("RMCOverheadSignNeonArcade", "light_hum")]
    [TestCase("RMCMachinePropBig11Flipped", "gas_vent")]
    [TestCase("RMCMachinePropSmallVent2", "gas_vent")]
    [TestCase("CMTelecomServerFilled", "server_fans")]
    [TestCase("RMCTelecomServerRack", "server_fans")]
    [TestCase("RMCFenceHybrisa", "fence")]
    [TestCase("RMCFenceHybrisaBroken", null)]
    [TestCase("CMSink", "drain")]
    [TestCase("CMSinkEmpty", null)]
    public void SelectsRealFixture(string id, string? expected)
        => Assert.That(CMUFacilityAudioSystem.FixtureClip(id), Is.EqualTo(expected));

    [TestCase("AU14AreaUSSGeorgeBushUpperPortSideFuelPumps", "Engineering")]
    [TestCase("AU14AreaUSSGeorgeBushFlightdeck", "Hangar")]
    [TestCase("AU14AreaUSSGeorgeBushAuxFlightDeck", "Hangar")]
    [TestCase("AU14AreaUSSGeorgeBushCrewAccommodationsOne", "Quarters")]
    [TestCase("AU14AreaUSSGeorgeBushAICoreLower", "Computer")]
    [TestCase("AU14AreaUSSGeorgeBushCombatInformationCenter", "Command")]
    [TestCase("AU14AreaUSSGeorgeBushHypersleep", "Cryo")]
    [TestCase("RMCAreaAlmayerEngineeringLowerEngineCore", "Engineering")]
    [TestCase("RMCAreaAlmayerMedicalOperatingRoomTwo", "Medical")]
    [TestCase("RMCAreaAlmayerCommandCic", "Command")]
    [TestCase("RMCAreaAlmayerCommandAiroom", "Computer")]
    [TestCase("RMCAreaAlmayerMaintLowerCryoCells", "Cryo")]
    [TestCase("AU14AreaUSSGeorgeBushUpperBowHallway", "Passage")]
    [TestCase("Unlabelled", "Passage")]
    public void UsesAreaIdInsteadOfLocalizedRoomName(string id, string expected)
    {
        Assert.That(CMUShipAmbienceSystem.Classify(id).ToString(), Is.EqualTo(expected));
    }
}
