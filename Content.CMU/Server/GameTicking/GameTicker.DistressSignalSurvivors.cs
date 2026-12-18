using Content.Server._RMC14.Vehicle;
using Content.Shared.GameTicking;

namespace Content.Server.GameTicking;

public sealed partial class GameTicker
{
    internal static readonly TimeSpan DistressSignalSurvivorAnnouncementLeadTime = TimeSpan.FromMinutes(1);

    private int? _announcedDistressSignalSurvivorCount;
    private bool _pendingVehicleAnnouncement;

    private void TryAnnounceDistressSignalSurvivors()
    {
        if (!IsDistressSignalSurvivorAnnouncementDue(
                LobbyEnabled,
                RunLevel,
                Paused,
                _auRoundSystem.VehiclePopulation.HasValue && !_pendingVehicleAnnouncement,
                _roundStartTime,
                _gameTiming.CurTime))
        {
            return;
        }

        TryLockAndAnnounceDistressSignalSurvivors();
    }

    private void EnsureDistressSignalSurvivorAnnouncement()
    {
        TryLockAndAnnounceDistressSignalSurvivors(revalidate: true);
    }

    private bool TryLockAndAnnounceDistressSignalSurvivors(bool revalidate = false)
    {
        var locked = _auRoundSystem.VehiclePopulation.HasValue;
        var rosterLocked = _auRoundSystem.TryLockDistressSignalThirdParties(out var survivorCount, revalidate);
        // Insurgency has no survivor roster, but uses the same lobby deadline and round-start fallback.
        if (!locked && (_auRoundSystem.SelectedPreset ?? CurrentPreset ?? Preset)?.ID == "Insurgency")
            _auRoundSystem.LockVehiclePopulation(_playerManager.PlayerCount);
        if (!locked && _auRoundSystem.VehiclePopulation.HasValue)
        {
            EntityManager.System<VehicleSupplySystem>().ReapplySupplyCatalogs();
            _pendingVehicleAnnouncement = true;
        }

        if (_pendingVehicleAnnouncement &&
            EntityManager.System<VehicleSupplySystem>().TryGetGovforVehicleAnnouncement(out var announcement))
        {
            _pendingVehicleAnnouncement = false;
            if (announcement != null)
                _chatManager.DispatchServerAnnouncement(announcement);
        }

        if (!rosterLocked)
            return false;

        if (_announcedDistressSignalSurvivorCount == survivorCount)
            return true;

        _announcedDistressSignalSurvivorCount = survivorCount;
        // a nightmare round's HIG are counted as survivors in the lobby, without naming them
        var announced = survivorCount + _auRoundSystem.DistressSignalHIGCount;
        var message = announced > 0
            ? Loc.GetString("cmu-distress-signal-survivors-spawning", ("count", announced))
            : Loc.GetString("cmu-distress-signal-no-survivors");
        _chatManager.DispatchServerAnnouncement(message);
        return true;
    }

    private void ResetDistressSignalSurvivorAnnouncement()
    {
        _announcedDistressSignalSurvivorCount = null;
        _pendingVehicleAnnouncement = false;
        _auRoundSystem.ResetLockedDistressSignalThirdParties();
    }

    internal static bool IsDistressSignalSurvivorAnnouncementDue(
        bool lobbyEnabled,
        GameRunLevel runLevel,
        bool paused,
        bool announcementSent,
        TimeSpan roundStartTime,
        TimeSpan currentTime)
    {
        if (!lobbyEnabled ||
            runLevel != GameRunLevel.PreRoundLobby ||
            paused ||
            announcementSent ||
            roundStartTime == TimeSpan.Zero)
        {
            return false;
        }

        var timeLeft = roundStartTime - currentTime;
        return timeLeft > TimeSpan.Zero && timeLeft <= DistressSignalSurvivorAnnouncementLeadTime;
    }
}
