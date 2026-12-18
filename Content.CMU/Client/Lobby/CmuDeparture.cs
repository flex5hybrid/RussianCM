using System.Linq;
using Content.Client.Administration.UI.CustomControls;
using Content.Client.CMU14.Yautja.Lobby;
using Content.Client.GameTicking.Managers;
using Content.Client.LateJoin;
using Content.Client.Lobby;
using Content.Client.Lobby.UI;
using Content.Client.Players.PlayTimeTracking;
using Content.Shared._RMC14.Prototypes;
using Content.Shared.CCVar;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Client.CMU14.Lobby;

/// <summary>Read only the job table sent to this player. Keep the chooser and roster in agreement.</summary>
internal static class CmuDeparture
{
    public static bool Enabled(Control owner, IConfigurationManager config)
        => owner.UserInterfaceManager.ActiveScreen is LobbyGui &&
           config.GetCVar(CCVars.CMULobbyTerminal) && config.GetCVar(CCVars.CrtUiEnabled);

    public static string Title(string? faction) => Loc.GetString(faction switch
    {
        "govfor" => "cmu-join-gov",
        "opfor" => "cmu-join-op",
        "hunt" or "hunters" => "cmu-join-hunt",
        "humans" or "colonists" => "cmu-join-civ",
        "other" => "cmu-join-ghost",
        _ => "cmu-join-all",
    });

    public static UICommandButton Observe(ClientGameTicker ticker) => new()
    {
        Name = "Observe",
        Text = Loc.GetString("ui-lobby-observe-button"),
        Command = "observe",
        WindowType = typeof(ObserveWarningWindow),
        Disabled = !ticker.IsGameStarted,
        MinHeight = 32,
        HorizontalExpand = true,
    };

    public static IEnumerable<(DepartmentPrototype Department, JobPrototype[] Jobs)> Departments(
        ClientGameTicker ticker, IPrototypeManager prototypes, YautjaHuntLobbySystem hunt,
        NetEntity station, string? faction)
    {
        if (!ticker.JobsAvailable.TryGetValue(station, out var slots))
            yield break;

        var departments = prototypes.EnumerateCM<DepartmentPrototype>().ToArray();
        Array.Sort(departments, DepartmentUIComparer.Instance);
        var sort = JobUIComparer.TryCreate(prototypes,
            ticker.JobWeightsByStation.GetValueOrDefault(station), out var comparer);

        foreach (var department in departments)
        {
            if (!LateJoinGui.DepartmentMatchesFilter(department, faction))
                continue;

            var jobs = department.Roles.Where(id => slots.ContainsKey(id) &&
                    LateJoinGui.JobMatchesFilter(faction, id) &&
                    (id != "CMUYautjaAncient" || hunt.AncientSlotAllowed))
                .Select(id => prototypes.Index(id)).ToArray();
            if (jobs.Length == 0)
                continue;
            if (sort)
                Array.Sort(jobs, comparer);
            yield return (department, jobs);
        }
    }

    public static int OpenJobs(ClientGameTicker ticker, IPrototypeManager prototypes, YautjaHuntLobbySystem hunt,
        JobRequirementsManager requirements, HumanoidCharacterProfile? profile, string faction)
    {
        var count = 0;
        foreach (var station in ticker.StationNames.Keys)
        {
            var seen = new HashSet<string>();
            foreach (var (_, jobs) in Departments(ticker, prototypes, hunt, station, faction))
            {
                foreach (var job in jobs)
                {
                    if (!seen.Add(job.ID))
                        continue;
                    if (ticker.JobsAvailable[station][job.ID] == 0 &&
                        !(job.ID == "CMUYautjaHunter" && hunt.BypassesSlotCap))
                        continue;
                    if (requirements.IsAllowed(job, profile, out _))
                        count++;
                }
            }
        }
        return count;
    }
}
