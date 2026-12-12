using Content.IntegrationTests.Fixtures;
using Content.Shared.CMU14.Forensics;
using Content.Shared.Forensics;
using Content.Shared.Forensics.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Paper;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization; // RuMC edit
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

            // RuMC edit start
            Assert.That(Print(scanner, user), Is.EqualTo(string.Join("\n",
                scan.LastScannedName,
                "",
                L("cmu-forensic-scanner-card-death"),
                L("cmu-forensic-scanner-cause-of-death") + " " + scan.CMUCauseOfDeath,
                L("cmu-forensic-scanner-time-since-death") + " " + scan.CMUTimeSinceDeath,
                "",
                L("cmu-forensic-scanner-matches"),
                "[bold]Jones[/bold]",
                "Smith",
                "",
                L("cmu-forensic-scanner-card-evidence"),
                L("forensic-scanner-interface-fingerprints"),
                "PRINT-1",
                "PRINT-2",
                L("forensic-scanner-interface-dnas"),
                "DNA-1",
                L("forensic-scanner-interface-fibers"),
                "black fibers",
                L("forensic-scanner-interface-residues"),
                "gunshot residue",
                "",
                L("cmu-forensic-scanner-card-injuries"),
                "Torso",
                L("cmu-forensic-scanner-severity-critical") + " internal bleeding",
                L("cmu-forensic-scanner-severity-minor") + " burn",
                "Left hand",
                L("cmu-forensic-scanner-severity-missing") + " missing")));
            // RuMC edit end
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

            // RuMC edit start
            var none = L("cmu-forensic-scanner-none");
            var matches = hasDna ? $"{L("cmu-forensic-scanner-matches")}\n{L("cmu-forensic-scanner-no-matches")}\n\n" : "";
            var dna = hasDna ? "DNA-1" : none;
            Assert.That(Print(scanner, user), Is.EqualTo($"Blood stain\n\n{matches}{L("cmu-forensic-scanner-card-evidence")}\n" +
                $"{L("forensic-scanner-interface-fingerprints")}\n{none}\n{L("forensic-scanner-interface-dnas")}\n{dna}\n" +
                $"{L("forensic-scanner-interface-fibers")}\n{none}\n{L("forensic-scanner-interface-residues")}\n{none}"));
            // RuMC edit end
        });
    }

    private static string L(string key) => Loc.GetString(key); // RuMC edit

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
