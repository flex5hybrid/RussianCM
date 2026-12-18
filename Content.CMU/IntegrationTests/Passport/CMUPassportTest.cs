using Content.IntegrationTests.Pair;
using Content.Server.CMU14.Passport;
using Content.Shared.CMU14.Passport;
using Content.Shared.Humanoid;
using Content.Shared.Preferences;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.CMU14.Passport;

[TestFixture]
public sealed class CMUPassportTest
{
    [TestCase("UAAmerica", "CMUPassportUANorthAmerica")]
    [TestCase("UABrazil", "CMUPassportUASouthAmerica")]
    [TestCase("UALuna", "CMUPassportUALunarOffworld")]
    [TestCase("UAOther", "CMUPassportUACaribbean")]
    [TestCase("UPPRussia", "CMUPassportUPP")]
    [TestCase("TWEJapan", "CMUPassportTWE")]
    [TestCase("CCANigeria", "CMUPassportCCA")]
    [TestCase("ICSCFrance", "CMUPassportICSC")]
    [TestCase("ProdigyNewSiam", "CMUPassportProdigy")]
    public async Task PassportFollowsOrigin(string origin, string expected)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            // Allegiance plays no part.
            var profile = HumanoidCharacterProfile.DefaultWithSpecies().WithAllegiance("WeylandYutani").WithOrigin(origin);
            var passport = server.EntMan.System<CMUPassportSystem>().GetPassportFor(profile);
            Assert.That(passport?.Id, Is.EqualTo(expected));
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IssuedPassportCarriesTheHoldersDetails()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var mob = entities.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var profile = HumanoidCharacterProfile.DefaultWithSpecies()
                .WithName("Ellen Louise Ripley")
                .WithAge(30)
                .WithSex(Sex.Female)
                .WithWeight(130)
                .WithAllegiance("UA")
                .WithOrigin("UAAmerica");

            var passport = entities.System<CMUPassportSystem>().GivePassport(mob, profile);
            Assert.That(passport, Is.Not.Null);

            var comp = entities.GetComponent<CMUPassportComponent>(passport!.Value);
            Assert.That(comp.Holder, Is.EqualTo("Ellen Louise Ripley"));
            Assert.That(comp.Number, Does.Match("^U[0-9]{8}$"));

            Assert.That(comp.Surname, Is.EqualTo("RIPLEY"));
            Assert.That(comp.GivenNames, Is.EqualTo("ELLEN LOUISE"));
            Assert.That(comp.SexCode, Is.EqualTo("F"));
            Assert.That(comp.Weight, Is.EqualTo("130 lb"));
            Assert.That(comp.Mrz1, Does.StartWith("P<UAMRIPLEY<<ELLEN<LOUISE"));
            Assert.That(comp.Mrz1, Has.Length.EqualTo(44));
            Assert.That(comp.Mrz2, Has.Length.EqualTo(44));
            Assert.That(comp.PortraitAppearance, Is.Not.Null, "the photo needs the holder's appearance");

            entities.DeleteEntity(passport.Value);
            entities.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }
}
