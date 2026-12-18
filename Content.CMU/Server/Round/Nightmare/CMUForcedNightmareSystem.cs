using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14.Threats;
using Content.Shared.GameTicking;
using Robust.Shared.Prototypes;

namespace Content.Server.CMU14.Round.Nightmare;

/// <summary>
///     Holds the nightmare scenario an admin forced from the lobby (<c>forcenightmare</c>), used in place of
///     the planet's random roll when the round starts.
/// </summary>
public sealed partial class CMUForcedNightmareSystem : EntitySystem
{
    /// <summary>Scenario to use; empty forces no nightmare. Null rolls as normal.</summary>
    public string? Forced { get; private set; }

    /// <summary>
    ///     Round-start survivor party forced with the scenario's bracket, replacing the rolled survivors and
    ///     ignoring the player count. Taken by ThirdPartySystem when the round starts.
    /// </summary>
    public ProtoId<ThirdPartyPrototype>? ForcedSurvivorParty { get; private set; }

    public override void Initialize()
    {
        SubscribeLocalEvent<RoundRestartCleanupEvent>(_ =>
        {
            Forced = null;
            ForcedSurvivorParty = null;
        });
    }

    public void Force(string? scenario, ProtoId<ThirdPartyPrototype>? survivorParty = null)
    {
        Forced = scenario;
        ForcedSurvivorParty = survivorParty;
    }

    /// <summary>The forced survivor party, if any. Used up once taken.</summary>
    public bool TryTakeForcedSurvivorParty(out ProtoId<ThirdPartyPrototype> party)
    {
        party = default;
        if (ForcedSurvivorParty is not { } forced)
            return false;

        ForcedSurvivorParty = null;
        party = forced;
        return true;
    }

    /// <summary>
    ///     The forced scenario, if one is set and it belongs to this planet's list (an empty one always does).
    ///     Used up once taken.
    /// </summary>
    public bool TryTakeForced(List<RMCNightmareScenario> scenarios, out string scenario)
    {
        scenario = string.Empty;
        if (Forced is not { } forced)
            return false;

        if (forced.Length > 0 && !scenarios.Exists(s => s.ScenarioName == forced))
            return false;

        Forced = null;
        scenario = forced;
        return true;
    }
}
