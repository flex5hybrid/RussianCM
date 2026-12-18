using System.Linq;
using System.Text;
using Content.Shared.Forensics.Components;
using Robust.Shared.Utility;

namespace Content.Shared.Forensics.Systems;

public sealed partial class SharedForensicScannerSystem
{
    private string FormatReport(ForensicScannerComponent scanner)
    {
        var text = new StringBuilder();
        text.AppendLine(scanner.LastScannedName);

        if (!string.IsNullOrEmpty(scanner.CMUCauseOfDeath) || !string.IsNullOrEmpty(scanner.CMUTimeSinceDeath))
        {
            text.AppendLine();
            text.AppendLine(Loc.GetString("cmu-forensic-scanner-card-death"));
            if (!string.IsNullOrEmpty(scanner.CMUCauseOfDeath))
                text.Append(Loc.GetString("cmu-forensic-scanner-cause-of-death")).Append(' ').AppendLine(scanner.CMUCauseOfDeath);
            if (!string.IsNullOrEmpty(scanner.CMUTimeSinceDeath))
                text.Append(Loc.GetString("cmu-forensic-scanner-time-since-death")).Append(' ').AppendLine(scanner.CMUTimeSinceDeath);
        }

        if (scanner.Fingerprints.Count > 0 || scanner.DNAs.Count > 0)
        {
            text.AppendLine();
            AppendList("cmu-forensic-scanner-matches", scanner.CMURecordMatches, "cmu-forensic-scanner-no-matches");
        }

        text.AppendLine();
        text.AppendLine(Loc.GetString("cmu-forensic-scanner-card-evidence"));
        AppendList("forensic-scanner-interface-fingerprints", scanner.Fingerprints);
        AppendList("forensic-scanner-interface-dnas", scanner.DNAs);
        AppendList("forensic-scanner-interface-fibers", scanner.Fibers);
        AppendList("forensic-scanner-interface-residues", scanner.Residues);

        if (scanner.CMUInjuries.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(Loc.GetString("cmu-forensic-scanner-card-injuries"));
            foreach (var location in scanner.CMUInjuries.GroupBy(injury => injury.Location))
            {
                text.AppendLine(location.Key);
                foreach (var injury in location)
                {
                    var severity = Loc.GetString($"cmu-forensic-scanner-severity-{injury.Severity.ToString().ToLowerInvariant()}");
                    text.Append(severity).Append(' ').AppendLine(injury.Description);
                }
            }
        }

        // The scanner displays literal text, while the paper reader interprets markup.
        return FormattedMessage.EscapeText(text.ToString());

        void AppendList(string heading, List<string> values, string empty = "cmu-forensic-scanner-none")
        {
            text.AppendLine(Loc.GetString(heading));
            if (values.Count == 0)
                text.AppendLine(Loc.GetString(empty));
            foreach (var value in values)
            {
                text.AppendLine(value);
            }
        }
    }
}
