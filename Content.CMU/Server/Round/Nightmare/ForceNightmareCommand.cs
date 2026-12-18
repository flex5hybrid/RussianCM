using System.Linq;
using Content.Server._RMC14.Rules;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Rules;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Round.Nightmare;

/// <summary>
///     forcenightmare &lt;planet&gt; &lt;scenario|none&gt;: from the lobby, sets next round's planet and the nightmare
///     insert scenario it starts with instead of rolling one.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed class ForceNightmareCommand : IConsoleCommand
{
    private const string None = "none";

    [Dependency] private IEntitySystemManager _systems = default!;

    public string Command => "forcenightmare";
    public string Description => "Sets next round's planet and forces one of its nightmare insert scenarios (or none).";
    public string Help => $"Usage: {Command} <planetPrototypeId> <scenario|{None}>";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length != 2)
        {
            shell.WriteError(Help);
            return;
        }

        if (_systems.GetEntitySystem<GameTicker>().RunLevel != GameRunLevel.PreRoundLobby)
        {
            shell.WriteError("This command can only be run in the lobby.");
            return;
        }

        if (!TryGetPlanet(args[0], out var planet))
        {
            shell.WriteError($"No planet with nightmare scenarios found with id {args[0]}.");
            return;
        }

        var scenarios = planet.Comp.NightmareScenarios ?? new();
        string scenario;
        if (args[1].Equals(None, StringComparison.OrdinalIgnoreCase))
        {
            scenario = string.Empty;
        }
        else if (scenarios.FirstOrDefault(s => s.ScenarioName == args[1]) is { } found)
        {
            scenario = found.ScenarioName;
        }
        else
        {
            shell.WriteError($"{planet.Proto.ID} has no nightmare scenario {args[1]}. It has: {string.Join(", ", scenarios.Select(s => s.ScenarioName))}.");
            return;
        }

        var distress = _systems.GetEntitySystem<CMDistressSignalRuleSystem>();
        distress.CancelPlanetVote();
        distress.SetPlanet(planet);
        var round = _systems.GetEntitySystem<AuRoundSystem>();
        round.SetPlanet(planet.Proto.ID);
        round.StopVoteSequence();
        _systems.GetEntitySystem<CMUForcedNightmareSystem>().Force(scenario);

        shell.WriteLine(scenario.Length == 0
            ? $"Next round's planet is {planet.Proto.ID}, with no nightmare scenario."
            : $"Next round's planet is {planet.Proto.ID}, with the {scenario} nightmare scenario.");
    }

    public CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        var planets = _systems.GetEntitySystem<RMCPlanetSystem>().GetAllPlanets()
            .Where(p => p.Comp.NightmareScenarios is { Count: > 0 })
            .ToList();

        if (args.Length == 1)
            return CompletionResult.FromHintOptions(planets.Select(p => p.Proto.ID).OrderBy(id => id), "<planetPrototypeId>");

        if (args.Length == 2)
        {
            var options = planets.FirstOrDefault(p => p.Proto.ID == args[0]).Comp?.NightmareScenarios?
                .Select(s => s.ScenarioName)
                .Append(None) ?? new[] { None };
            return CompletionResult.FromHintOptions(options, "<scenario|none>");
        }

        return CompletionResult.Empty;
    }

    private bool TryGetPlanet(string id, out RMCPlanet planet)
    {
        foreach (var candidate in _systems.GetEntitySystem<RMCPlanetSystem>().GetAllPlanets())
        {
            if (candidate.Proto.ID != id || candidate.Comp.NightmareScenarios is not { Count: > 0 })
                continue;

            planet = candidate;
            return true;
        }

        planet = default;
        return false;
    }
}
