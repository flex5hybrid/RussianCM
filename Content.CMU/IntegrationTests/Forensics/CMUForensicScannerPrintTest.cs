using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Forensics;
using Content.Shared.Forensics;
using Content.Shared.Forensics.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Paper;
using Robust.Shared.GameObjects;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.CMU14.Forensics;

public sealed class CMUForensicScannerPrintTest : GameTest
{
    [Test]
    public async Task PrintsAllFindingsInDisplayOrder()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var scanner = SEntMan.SpawnAtPosition("ForensicScanner", map.GridCoords);
            var scan = SComp<ForensicScannerComponent>(scanner);
            scan.LastScannedName = "Subject A";
            scan.CMUCauseOfDeath = "Blood loss";
            scan.CMUTimeSinceDeath = "about 5 minutes ago";
            scan.CMURecordMatches = ["[bold]Jones[/bold]", "Smith"];
            scan.Fingerprints = ["PRINT-1", "PRINT-2"];
            scan.DNAs = ["DNA-1"];
            scan.Fibers = ["black fibers"];
            scan.Residues = ["gunshot residue"];
            scan.CMUInjuries =
            [
                new("Torso", "internal bleeding", CMUForensicInjurySeverity.Critical),
                new("Left hand", "missing", CMUForensicInjurySeverity.Missing),
                new("Torso", "burn", CMUForensicInjurySeverity.Minor),
            ];

            Assert.That(Print(scanner, user), Is.EqualTo("""
                Subject A

                Death
                Cause of death: Blood loss
                Time Since Death about 5 minutes ago

                Record Matches
                [bold]Jones[/bold]
                Smith

                Evidence
                Fingerprints
                PRINT-1
                PRINT-2
                DNAs
                DNA-1
                Fibers
                black fibers
                Residues
                gunshot residue

                Injuries
                Torso
                CRITICAL internal bleeding
                MINOR burn
                Left hand
                MISSING missing
                """.ReplaceLineEndings("\n")));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task PrintsEmptyFindingsAndOnlyApplicableSections(bool hasDna)
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var user = SEntMan.SpawnAtPosition("CMMobHuman", map.GridCoords);
            var scanner = SEntMan.SpawnAtPosition("ForensicScanner", map.GridCoords);
            var scan = SComp<ForensicScannerComponent>(scanner);
            scan.LastScannedName = "Blood stain";
            if (hasDna)
                scan.DNAs.Add("DNA-1");

            var matches = hasDna ? "Record Matches\nNo matching records\n\n" : "";
            var dna = hasDna ? "DNA-1" : "None found";
            Assert.That(Print(scanner, user), Is.EqualTo($"Blood stain\n\n{matches}Evidence\n" +
                $"Fingerprints\nNone found\nDNAs\n{dna}\nFibers\nNone found\nResidues\nNone found"));
        });
    }

    private string Print(EntityUid scanner, EntityUid user)
    {
        SEntMan.EventBus.RaiseLocalEvent(scanner,
            (object) new ForensicScannerPrintMessage { Actor = user, UiKey = ForensicScannerUiKey.Key });
        var hands = Server.System<SharedHandsSystem>();
        Assert.That(hands.TryGetActiveItem(user, out var paper), Is.True);
        var content = SComp<PaperComponent>(paper!.Value).Content;
        return FormattedMessage.RemoveMarkupOrThrow(content).ReplaceLineEndings("\n").TrimEnd('\n');
    }
}
