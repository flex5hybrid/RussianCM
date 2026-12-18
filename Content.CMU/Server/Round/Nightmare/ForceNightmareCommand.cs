using System.Linq;
using Content.Server._RMC14.Rules;
using Content.Server.Administration;
using Content.Server.GameTicking;
using Content.Shared._RMC14.Rules;
using Content.Shared.Administration;
using Content.Shared.CMU14.Threats;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Round.Nightmare;

/// <summary>
///     forcenightmare &lt;planet&gt; &lt;scenario|none&gt; [bracket]: from the lobby, sets next round's planet and the
///     nightmare insert scenario it starts with instead of rolling one. A bracket the scenario lists (small, medium,
///     large) also forces its round-start survivor party whatever the player count, e.g. to test the Charon's Crucible HIG.
/// </summary>
[AdminCommand(AdminFlags.Round)]
public sealed class ForceNightmareCommand : IConsoleCommand
{
    private const string None = "none";

    private static readonly Dictionary<string, string> BracketAliases = new()
    {
        ["low"] = "small",
        ["mid"] = "medium",
        ["high"] = "large",
    };

    [Dependency] private IEntitySystemManager _systems = default!;

    public string Command => "forcenightmare";
    public string Description => "Sets next round's planet and forces one of its nightmare insert scenarios (or none).";
    public string Help => $"Usage: {Command} <planetPrototypeId> <scenario|{None}> [bracket]";

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length is not (2 or 3))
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
        RMCNightmareScenario? found = null;
        if (args[1].Equals(None, StringComparison.OrdinalIgnoreCase))
        {
            scenario = string.Empty;
        }
        else if (scenarios.FirstOrDefault(s => s.ScenarioName == args[1]) is { } match)
        {
            found = match;
            scenario = match.ScenarioName;
        }
        else
        {
            shell.WriteError($"{planet.Proto.ID} has no nightmare scenario {args[1]}. It has: {string.Join(", ", scenarios.Select(s => s.ScenarioName))}.");
            return;
        }

        ProtoId<ThirdPartyPrototype>? survivorParty = null;
        string? bracket = null;
        if (args.Length == 3)
        {
            bracket = args[2].ToLowerInvariant();
            // low/mid/high read as the small/medium/large brackets when the scenario doesn't name them itself
            if (found != null && !found.Brackets.ContainsKey(bracket) &&
                BracketAliases.TryGetValue(bracket, out var alias) && found.Brackets.ContainsKey(alias))
            {
                bracket = alias;
            }

            if (found == null)
            {
                shell.WriteError("A bracket needs a nightmare scenario, not none.");
                return;
            }

            if (!found.Brackets.TryGetValue(bracket, out var party))
            {
                shell.WriteError(found.Brackets.Count == 0
                    ? $"{found.ScenarioName} has no brackets."
                    : $"{found.ScenarioName} has no bracket {args[2]}. It has: {string.Join(", ", found.Brackets.Keys)}.");
                return;
            }

            survivorParty = party;
        }

        var distress = _systems.GetEntitySystem<CMDistressSignalRuleSystem>();
        distress.CancelPlanetVote();
        distress.SetPlanet(planet);
        var round = _systems.GetEntitySystem<AuRoundSystem>();
        round.SetPlanet(planet.Proto.ID);
        round.StopVoteSequence();
        _systems.GetEntitySystem<CMUForcedNightmareSystem>().Force(scenario, survivorParty);

        shell.WriteLine(scenario.Length == 0
            ? $"Next round's planet is {planet.Proto.ID}, with no nightmare scenario."
            : survivorParty is { } forcedParty
                ? $"Next round's planet is {planet.Proto.ID}, with the {scenario} nightmare scenario and the {bracket} bracket ({forcedParty})."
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

        if (args.Length == 3)
        {
            var brackets = planets.FirstOrDefault(p => p.Proto.ID == args[0]).Comp?.NightmareScenarios?
                .FirstOrDefault(s => s.ScenarioName == args[1])?.Brackets.Keys ?? Enumerable.Empty<string>();
            return CompletionResult.FromHintOptions(brackets, "[bracket]");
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
