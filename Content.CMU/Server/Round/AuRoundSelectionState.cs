using Content.Server.GameTicking.Presets;
using Content.Shared._RMC14.Rules;
using Content.Shared.CMU14;
using Content.Shared.CMU14.Threats;
using Content.Shared.CMU14.util;

namespace Content.Server.CMU14.Round;

internal sealed class AuRoundSelectionState
{
    public GamePresetPrototype? SelectedPreset { get; set; }
    public RMCPlanetMapPrototypeComponent? SelectedPlanet { get; set; }
    public string? SelectedPlanetId { get; set; }
    public ThreatPrototype? SelectedThreat { get; set; }
    public string? SelectedGovforShip { get; set; }
    public string? SelectedOpforShip { get; set; }
    public List<ThirdPartyPrototype> SelectedThirdParties { get; } = new();
    public HashSet<ThirdPartyPrototype> SpawnedThirdParties { get; } = new();
    public bool DistressSignalThirdPartiesLocked { get; set; }
    public bool DistressSignalThirdPartyFillCompleted { get; set; }
    public Dictionary<string, int> LockedSurvivorSlots { get; } = new();
    public int DistressSignalSurvivorCount { get; set; }
    /// <summary>HIG coming with the locked survivor parties (their <c>lobbyHIGGroups</c>).</summary>
    public int DistressSignalHIGCount { get; set; }
    public int? VehiclePopulation { get; private set; }

    // Revalidating an empty survivor roster must not move the vehicle thresholds.
    public void LockVehiclePopulation(int connectedPlayers) => VehiclePopulation ??= connectedPlayers;
    /// <summary>Planet rare parties that rolled in for this Distress Signal round, with their arrival time.</summary>
    public List<(ThirdPartyPrototype Party, TimeSpan Arrival)> RareThirdPartyArrivals { get; } = new();

    public void Reset()
    {
        SelectedPreset = null;
        SelectedPlanet = null;
        SelectedPlanetId = null;
        SelectedThreat = null;
        SelectedGovforShip = null;
        SelectedOpforShip = null;
        SelectedThirdParties.Clear();
        SpawnedThirdParties.Clear();
        DistressSignalThirdPartiesLocked = false;
        DistressSignalThirdPartyFillCompleted = false;
        LockedSurvivorSlots.Clear();
        DistressSignalSurvivorCount = 0;
        DistressSignalHIGCount = 0;
        VehiclePopulation = null;
        RareThirdPartyArrivals.Clear();
    }

    public void ResetDistressSignalThirdPartyLock()
    {
        if (DistressSignalThirdPartiesLocked)
            SelectedThirdParties.Clear();

        DistressSignalThirdPartiesLocked = false;
        DistressSignalThirdPartyFillCompleted = false;
        LockedSurvivorSlots.Clear();
        DistressSignalSurvivorCount = 0;
        DistressSignalHIGCount = 0;
        VehiclePopulation = null;
        RareThirdPartyArrivals.Clear();
    }

    public void SetPlanet(string planetId, RMCPlanetMapPrototypeComponent planet)
    {
        if (SelectedPlanetId != planetId && LockedSurvivorSlots.Count > 0)
            ResetDistressSignalThirdPartyLock();

        SelectedPlanetId = planetId;
        SelectedPlanet = planet;
    }
}
