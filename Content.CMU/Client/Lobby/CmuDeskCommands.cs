using System.Linq;

namespace Content.Client.CMU14.Lobby;

internal static class CmuDeskCommands
{
    internal static bool TryLevel(string command, out int z)
    {
        z = 0;
        return command.StartsWith("map z", StringComparison.Ordinal) &&
               int.TryParse(command.AsSpan(5), System.Globalization.NumberStyles.AllowLeadingSign,
                   System.Globalization.CultureInfo.InvariantCulture, out z);
    }

    public static string[] Complete(string prefix, IEnumerable<string> programs, IEnumerable<int> floors)
    {
        var commands = new[] { "status", "orbit", "scan", "map", "route", "ship", "crew", "brief", "log",
            "help", "reboot", "calibrate", "surface", "stats", "profile", "chat" };
        return commands.Concat(programs).Concat(floors.Select(z => $"map z{z:+0;-0;0}"))
            .Where(s => s.StartsWith(prefix.TrimStart(), StringComparison.OrdinalIgnoreCase))
            .Distinct().Order(StringComparer.Ordinal).ToArray();
    }
}
