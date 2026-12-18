using System;
using System.Collections.Generic;
using Content.Server.CMU14.Squads;
using Content.Shared.CMU14.Squads.Preference;
using NUnit.Framework;

namespace Content.Tests.CMU14.Squads;

[TestFixture]
[TestOf(typeof(CMUSquadPicker))]
public sealed class CMUSquadPickerTest
{
    private const string Alpha = "SquadGovfor";
    private const string Bravo = "SquadGovforBravo";
    private const string Charlie = "SquadGovforCharlie";

    private static CMUSquadPickCandidate[] Squads(
        (int Members, int RoleCount, bool Led) alpha,
        (int Members, int RoleCount, bool Led) bravo,
        (int Members, int RoleCount, bool Led) charlie)
    {
        return new[]
        {
            new CMUSquadPickCandidate(Alpha, alpha.Members, alpha.RoleCount, alpha.Led),
            new CMUSquadPickCandidate(Bravo, bravo.Members, bravo.RoleCount, bravo.Led),
            new CMUSquadPickCandidate(Charlie, charlie.Members, charlie.RoleCount, charlie.Led),
        };
    }

    [Test]
    public void NoPreferenceKeepsTheBalance()
    {
        var squads = Squads((5, 0, false), (3, 0, false), (4, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.Rifleman, null), Is.EqualTo(Bravo),
            "riflemen without a preference fill the smallest squad");

        squads = Squads((2, 1, false), (2, 1, false), (6, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.Specialist, null), Is.EqualTo(Charlie),
            "specialists without a preference go to the squad with the fewest of their role");

        squads = Squads((3, 0, true), (2, 0, false), (1, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.SquadLeader, null), Is.EqualTo(Charlie),
            "squad leaders without a preference go to an unled squad, the smallest first");

        squads = Squads((2, 0, false), (2, 0, false), (2, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.Specialist, null), Is.EqualTo(Alpha),
            "full ties go to the first squad");
    }

    [Test]
    public void SpecialistGetsPreferenceWhileTheSquadStillNeedsOne()
    {
        var squads = Squads((1, 0, false), (8, 0, false), (1, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.Specialist, Bravo), Is.EqualTo(Bravo),
            "a squad with none of the role takes the specialist, however big it is");

        squads = Squads((3, 1, false), (3, 1, false), (3, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.Specialist, Bravo), Is.EqualTo(Charlie),
            "a second specialist does not go to the preferred squad while another squad has none");

        squads = Squads((3, 1, false), (3, 1, false), (3, 1, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.Specialist, Charlie), Is.EqualTo(Charlie),
            "once every squad has one, the preference decides again");
    }

    [Test]
    public void SquadLeaderGetsPreferenceOnlyIfUnled()
    {
        var squads = Squads((1, 0, false), (5, 0, false), (1, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.SquadLeader, Bravo), Is.EqualTo(Bravo));

        squads = Squads((1, 0, false), (5, 0, true), (2, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.SquadLeader, Bravo), Is.EqualTo(Alpha),
            "a squad already led by a squad leader does not get a second one");

        squads = Squads((4, 0, true), (5, 0, true), (2, 0, true));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.SquadLeader, Bravo), Is.EqualTo(Bravo),
            "with every squad led, the preference decides");
    }

    [TestCase(0, 0, 0, true, TestName = "Rifleman preference: even squads")]
    [TestCase(1, 0, 0, true, TestName = "Rifleman preference: one ahead becomes two ahead")]
    [TestCase(2, 0, 0, false, TestName = "Rifleman preference: two ahead would become three ahead")]
    [TestCase(4, 3, 4, true, TestName = "Rifleman preference: measured from the squad with the fewest")]
    [TestCase(4, 2, 4, false, TestName = "Rifleman preference: one short squad blocks it")]
    [TestCase(0, 5, 5, true, TestName = "Rifleman preference: the smallest squad is always fine")]
    public void RiflemanGetsPreferenceWithinTwoOfTheFewest(int preferred, int other1, int other2, bool honored)
    {
        // Members are set so the balance would never pick Alpha on its own.
        var squads = Squads((20, preferred, false), (1, other1, false), (2, other2, false));
        var picked = CMUSquadPicker.Pick(squads, CMUSquadPickRole.Rifleman, Alpha);

        if (honored)
            Assert.That(picked, Is.EqualTo(Alpha));
        else
            Assert.That(picked, Is.EqualTo(Bravo), "falls back to the squad with the fewest people");
    }

    [Test]
    public void RiflemenStackOnTheirPreferenceUntilTheCap()
    {
        var counts = new[] { 0, 0, 0 };
        var ids = new[] { Alpha, Bravo, Charlie };
        var picks = new List<string>();
        for (var i = 0; i < 9; i++)
        {
            var squads = new CMUSquadPickCandidate[3];
            for (var s = 0; s < 3; s++)
                squads[s] = new CMUSquadPickCandidate(ids[s], counts[s], counts[s], false);

            var picked = CMUSquadPicker.Pick(squads, CMUSquadPickRole.Rifleman, Alpha)!;
            picks.Add(picked);
            counts[Array.IndexOf(ids, picked)]++;
        }

        Assert.That(picks[0], Is.EqualTo(Alpha));
        Assert.That(picks[1], Is.EqualTo(Alpha));
        Assert.That(picks[2], Is.Not.EqualTo(Alpha), "a third rifleman would put Alpha three ahead");
        Assert.That(counts[0] - Math.Min(counts[1], counts[2]), Is.LessThanOrEqualTo(2));
        Assert.That(counts[0], Is.GreaterThan(counts[1]), "the preferred squad still ends up the biggest");
    }

    [Test]
    public void UnknownPreferenceIsIgnored()
    {
        var squads = Squads((5, 0, false), (3, 0, false), (4, 0, false));
        Assert.That(CMUSquadPicker.Pick(squads, CMUSquadPickRole.Rifleman, "SquadGovforFoxtrot"), Is.EqualTo(Bravo));
        Assert.That(CMUSquadPicker.Pick(Array.Empty<CMUSquadPickCandidate>(), CMUSquadPickRole.Rifleman, Alpha), Is.Null);
    }

    [Test]
    public void PreferenceMirrorsAcrossSides()
    {
        Assert.That(CMUPlatoonSquads.Govfor, Has.Length.EqualTo(CMUPlatoonSquads.Opfor.Length));
        for (var i = 0; i < CMUPlatoonSquads.Govfor.Length; i++)
        {
            Assert.That(CMUPlatoonSquads.GetPreferred(CMUPlatoonSquads.Govfor[i], CMUPlatoonSquads.Opfor),
                Is.EqualTo(CMUPlatoonSquads.Opfor[i]), "a GOVFOR preference picks the mirrored OPFOR squad");
            Assert.That(CMUPlatoonSquads.GetPreferred(CMUPlatoonSquads.Opfor[i], CMUPlatoonSquads.Govfor),
                Is.EqualTo(CMUPlatoonSquads.Govfor[i]), "an OPFOR preference picks the mirrored GOVFOR squad");
        }

        Assert.That(CMUPlatoonSquads.GetSlot(null), Is.EqualTo(-1));
        Assert.That(CMUPlatoonSquads.GetSlot("SquadGovforFoxtrot"), Is.EqualTo(-1));
        Assert.That(CMUPlatoonSquads.GetPreferred("SquadAlpha", CMUPlatoonSquads.Govfor), Is.Null,
            "USCM squads are not platoon squads");
    }
}
