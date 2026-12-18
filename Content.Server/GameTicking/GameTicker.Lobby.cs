using System.Collections.Generic;
using System.Linq;
using Content.Shared.Maps;
using Content.Shared.CMU14.Lobby; // CMU14: public side selections.
using Content.Shared.GameTicking;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Content.Server.CMU14.Round;

namespace Content.Server.GameTicking
{
    public sealed partial class GameTicker
    {
        [Dependency] private AuRoundSystem _auRoundSystem = default!;
        [Dependency] private PlatoonSpawnRuleSystem _platoonSpawnRuleSystem = default!;

        [ViewVariables]
        private readonly Dictionary<NetUserId, PlayerGameStatus> _playerGameStatuses = new();

        [ViewVariables]
        private TimeSpan _roundStartTime;

        /// <summary>
        /// How long before RoundStartTime do we load maps.
        /// </summary>
        [ViewVariables]
        public TimeSpan RoundPreloadTime { get; } = TimeSpan.FromSeconds(15);

        [ViewVariables]
        private TimeSpan _pauseTime;

        [ViewVariables]
        public new bool Paused { get; set; }

        [ViewVariables]
        private bool _roundStartCountdownHasNotStartedYetDueToNoPlayers;

        /// <summary>
        /// The game status of a players user Id. May contain disconnected players
        /// </summary>
        public IReadOnlyDictionary<NetUserId, PlayerGameStatus> PlayerGameStatuses => _playerGameStatuses;

        public void UpdateInfoText()
        {
            var filter = Filter.Empty().AddPlayers(
                _playerManager.NetworkedSessions.Where(session => session.Channel.IsConnected));
            // CMU14: use the same approved selections for both lobby events.
            // RaiseNetworkEvent(GetInfoMsg(), filter);
            // RaiseNetworkEvent(GetRoundStatusMsg(), filter);
            var info = GetInfoMsg();
            RaiseNetworkEvent(info, filter);
            RaiseNetworkEvent(GetRoundStatusMsg(info.Orbit), filter);
        }

        private string GetPlanetMapName()
        {
            var selectedPlanet = _auRoundSystem.GetSelectedPlanet();
            if (!string.IsNullOrWhiteSpace(selectedPlanet?.VoteName))
                return selectedPlanet.VoteName;

            if (!string.IsNullOrWhiteSpace(selectedPlanet?.MapId) &&
                _prototypeManager.TryIndex<GameMapPrototype>(selectedPlanet.MapId, out var selectedPlanetMap))
            {
                return selectedPlanetMap.MapName;
            }

            if (!string.IsNullOrWhiteSpace(_distressSignal.SelectedPlanetMapName))
                return _distressSignal.SelectedPlanetMapName;

            return Loc.GetString("game-ticker-no-map-selected-plain");
        }

        // CMU14: private string GetShipMapName()
        private string GetShipMapName(LobbyOrbitInfo orbit)
        {
            var shipNames = new List<string>();
            // CMU14: a hidden platoon must not advertise its ship in the status bar.
            // AddShipMapName(_auRoundSystem.GetSelectedGovforShip(), shipNames);
            // AddShipMapName(_auRoundSystem.GetSelectedOpforShip(), shipNames);
            AddShipMapName(orbit.Govfor.ShipId, shipNames);
            AddShipMapName(orbit.Opfor.ShipId, shipNames);

            if (shipNames.Count > 0)
                return string.Join(" / ", shipNames.Distinct());

            return Loc.GetString("ui-escape-status-no-ship");
        }

        private void AddShipMapName(string? mapId, List<string> shipNames)
        {
            if (string.IsNullOrWhiteSpace(mapId))
                return;

            if (_prototypeManager.TryIndex<GameMapPrototype>(mapId, out var shipMap))
            {
                shipNames.Add(shipMap.MapName);
                return;
            }

            shipNames.Add(mapId);
        }

        private string LocalizeOrRaw(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return string.Empty;

            return Loc.TryGetString(text, out var localized)
                ? localized
                : text;
        }

        // CMU14: private string GetInfoText()
        private string GetInfoText(int readyCount, LobbyOrbitInfo orbit)
        {
            var preset = CurrentPreset ?? Preset;
            if (preset == null)
            {
                return string.Empty;
            }

            var playerCount = $"{_playerManager.PlayerCount}";
            // CMU14: GetInfoMsg filters disconnected sessions before building either view.
            // var readyCount = _playerGameStatuses.Values.Count(x => x == PlayerGameStatus.ReadyToPlay);
            var planetName = GetPlanetMapName();

            // CMU14: preserve the original ship ID format for localized announcements.
            // var govforShip = _auRoundSystem.GetSelectedGovforShip();
            // var opforShip = _auRoundSystem.GetSelectedOpforShip();
            var govforShip = orbit.Govfor.ShipId;
            var opforShip = orbit.Opfor.ShipId;
            var govforShipDisplay = !string.IsNullOrWhiteSpace(govforShip) ? govforShip : Loc.GetString("lobby-info-none"); // CMU14: Hardcode localization
            var opforShipDisplay = !string.IsNullOrWhiteSpace(opforShip) ? opforShip : Loc.GetString("lobby-info-none"); // CMU14: Hardcode localization

            var displayPreset = Decoy ?? preset;
            var gmTitle = LocalizeOrRaw(displayPreset.ModeTitle);
            var desc = LocalizeOrRaw(displayPreset.Description);
            // CMU14 Hardcode localization Begin: removing hardcode for easy localization in downstreams
            // CMU14: use the public platoon names from the same snapshot.
            // var govforPlatoon = _platoonSpawnRuleSystem.SelectedGovforPlatoon is { } govforPlatoonProto ? Loc.GetString(govforPlatoonProto.Name) : null;
            // var opforPlatoon = _platoonSpawnRuleSystem.SelectedOpforPlatoon is { } opforPlatoonProto ? Loc.GetString(opforPlatoonProto.Name) : null;
            var govforPlatoon = orbit.Govfor.PlatoonName;
            var opforPlatoon = orbit.Opfor.PlatoonName;
            var govforPlatoonDisplay = !string.IsNullOrWhiteSpace(govforPlatoon) ? govforPlatoon : Loc.GetString("lobby-info-none");
            var opforPlatoonDisplay = !string.IsNullOrWhiteSpace(opforPlatoon) ? opforPlatoon : Loc.GetString("lobby-info-none");
            // CMU14 End
            return Loc.GetString(
                RunLevel == GameRunLevel.PreRoundLobby
                    ? "game-ticker-get-info-preround-text"
                    : "game-ticker-get-info-text",
                ("roundId", RoundId),
                ("playerCount", playerCount),
                ("readyCount", readyCount),
                ("planetName", planetName),
                ("govforShip", govforShipDisplay),
                ("opforShip", opforShipDisplay),
                ("govforPlatoon", govforPlatoonDisplay),
                ("opforPlatoon", opforPlatoonDisplay),
                ("mapName", GetPlanetMapName()),
                ("gmTitle", gmTitle),
                ("desc", desc));
        }

        /// <summary>
        ///     Structured round info for the lobby table. Order matters: these are laid out two
        ///     columns per row, each heading with its value directly underneath.
        /// </summary>
        // CMU14: private List<LobbyRoundInfoField> GetRoundInfoFields()
        private List<LobbyRoundInfoField> GetRoundInfoFields(int readyCount, LobbyOrbitInfo orbit)
        {
            const string govforColor = "#007EE7";
            const string opforColor = "#FF2000";

            // CMU14: var preset = CurrentPreset ?? Preset;
            var preset = Decoy ?? CurrentPreset ?? Preset;
            if (preset == null)
                return new List<LobbyRoundInfoField>();

            string Display(string? value) => !string.IsNullOrWhiteSpace(value) ? value : Loc.GetString("lobby-info-none"); // CMU14: Hardcode localization

            // Order is the display order - the lobby renders these in sequence, so this list is
            // where the panel's reading order is decided. Planet and gamemode lead because they are
            // what a player checks first to decide whether to ready up; the GOVFOR/OPFOR pairs are
            // reference detail read afterwards, and each pair is kept adjacent so the two sides sit
            // side by side in the two-column grid rather than stacking.
            return new List<LobbyRoundInfoField>
            {
                new(Loc.GetString("lobby-info-planet"), Display(GetPlanetMapName())),
                new(Loc.GetString("lobby-info-gamemode"), Display(LocalizeOrRaw(preset.ModeTitle))),
                // CMU14: do not bypass the public side projection in the round table.
                // new(Loc.GetString("lobby-info-govfor-ship"), Display(_auRoundSystem.GetSelectedGovforShip()), govforColor),
                // new(Loc.GetString("lobby-info-opfor-ship"), Display(_auRoundSystem.GetSelectedOpforShip()), opforColor),
                // new(Loc.GetString("lobby-info-govfor-platoon"), Display(_platoonSpawnRuleSystem.SelectedGovforPlatoon is { } govforPlatoonInfo ? Loc.GetString(govforPlatoonInfo.Name) : null), govforColor), // CMU14: Hardcode localization
                // new(Loc.GetString("lobby-info-opfor-platoon"), Display(_platoonSpawnRuleSystem.SelectedOpforPlatoon is { } opforPlatoonInfo ? Loc.GetString(opforPlatoonInfo.Name) : null), opforColor), // CMU14: Hardcode localization
                new(Loc.GetString("lobby-info-govfor-ship"), Display(orbit.Govfor.ShipId), govforColor),
                new(Loc.GetString("lobby-info-opfor-ship"), Display(orbit.Opfor.ShipId), opforColor),
                new(Loc.GetString("lobby-info-govfor-platoon"), Display(orbit.Govfor.PlatoonName), govforColor),
                new(Loc.GetString("lobby-info-opfor-platoon"), Display(orbit.Opfor.PlatoonName), opforColor),
                new(Loc.GetString("lobby-info-players"), Loc.GetString(
                    "lobby-info-players-value",
                    ("count", _playerManager.PlayerCount),
                    ("ready", readyCount))), // CMU14: count connected players only.
            };
        }

        private TickerConnectionStatusEvent GetConnectionStatusMsg()
        {
            return new TickerConnectionStatusEvent(RoundStartTimeSpan);
        }

        private TickerLobbyStatusEvent GetStatusMsg(ICommonSession session)
        {
            _playerGameStatuses.TryGetValue(session.UserId, out var status);
            // CMU14: map preload status.
            return new TickerLobbyStatusEvent(RunLevel != GameRunLevel.PreRoundLobby, LobbyBackground, status == PlayerGameStatus.ReadyToPlay, _roundStartTime, RoundPreloadTime, RoundStartTimeSpan, Paused, _map.MapExists(DefaultMap));
        }

        private void SendStatusToAll()
        {
            foreach (var player in _playerManager.Sessions)
            {
                RaiseNetworkEvent(GetStatusMsg(player), player.Channel);
            }
        }

        private TickerLobbyInfoEvent GetInfoMsg()
        {
            // CMU14 Lobby snapshot Begin: retained statuses can outlive a connection.
            var readyCount = 0;
            foreach (var session in _playerManager.NetworkedSessions)
            {
                if (session.Status == Robust.Shared.Enums.SessionStatus.InGame && session.Channel.IsConnected &&
                    _playerGameStatuses.GetValueOrDefault(session.UserId) == PlayerGameStatus.ReadyToPlay)
                    readyCount++;
            }

            // return new (GetInfoText(), GetRoundInfoFields(), GetLobbyLineup());
            var orbit = GetLobbyOrbit();
            return new (GetInfoText(readyCount, orbit), GetRoundInfoFields(readyCount, orbit), GetLobbyLineup(), orbit);
            // CMU14 End
        }

        // CMU14: private TickerRoundStatusEvent GetRoundStatusMsg()
        private TickerRoundStatusEvent GetRoundStatusMsg(LobbyOrbitInfo? orbit = null)
        {
            // CMU14: var preset = CurrentPreset ?? Preset;
            var preset = Decoy ?? CurrentPreset ?? Preset;
            var gamemodeTitle = preset != null
                ? LocalizeOrRaw(preset.ModeTitle)
                : Loc.GetString("ui-escape-status-unknown");

            return new TickerRoundStatusEvent(
                GetPlanetMapName(),
                // CMU14: GetShipMapName(),
                GetShipMapName(orbit ?? GetLobbyOrbit()),
                RoundId,
                _playerManager.PlayerCount,
                gamemodeTitle,
                RoundStartTimeSpan,
                RealRoundDuration(),
                RunLevel != GameRunLevel.PreRoundLobby);
        }

        private TimeSpan RealRoundDuration()
        {
            if (RunLevel == GameRunLevel.PreRoundLobby || _roundStartDateTime == default)
                return TimeSpan.Zero;

            var elapsed = DateTime.UtcNow - _roundStartDateTime;
            return elapsed < TimeSpan.Zero ? TimeSpan.Zero : elapsed;
        }

        private void UpdateLateJoinStatus()
        {
            RaiseNetworkEvent(new TickerLateJoinStatusEvent(DisallowLateJoin));
        }

        public bool PauseStart(bool pause = true)
        {
            if (Paused == pause)
            {
                return false;
            }

            Paused = pause;

            if (pause)
            {
                _pauseTime = _gameTiming.CurTime;
            }
            else if (_pauseTime != default)
            {
                _roundStartTime += _gameTiming.CurTime - _pauseTime;
            }

            RaiseNetworkEvent(new TickerLobbyCountdownEvent(_roundStartTime, Paused));

            _chatManager.DispatchServerAnnouncement(Loc.GetString(Paused
                ? "game-ticker-pause-start"
                : "game-ticker-pause-start-resumed"));

            return true;
        }

        public bool TogglePause()
        {
            PauseStart(!Paused);
            return Paused;
        }

        private bool HasEnoughPlayersForLobbyStart()
        {
            return LobbyMinimumPlayerGate.HasEnoughPlayers(_playerManager.PlayerCount, LobbyMinimumPlayers);
        }

        private void UpdateLobbyCountdownForPlayerCount(bool notify = true, bool resetCountdown = false)
        {
            if (!LobbyEnabled || RunLevel != GameRunLevel.PreRoundLobby)
                return;

            if (!HasEnoughPlayersForLobbyStart())
            {
                if (_roundStartCountdownHasNotStartedYetDueToNoPlayers && _roundStartTime == TimeSpan.Zero)
                    return;

                _roundStartCountdownHasNotStartedYetDueToNoPlayers = true;
                ResetDistressSignalSurvivorAnnouncement();
                _roundStartTime = TimeSpan.Zero;
            }
            else
            {
                if (!resetCountdown && !_roundStartCountdownHasNotStartedYetDueToNoPlayers && _roundStartTime != TimeSpan.Zero)
                    return;

                _roundStartCountdownHasNotStartedYetDueToNoPlayers = false;
                ResetDistressSignalSurvivorAnnouncement();
                _roundStartTime = _gameTiming.CurTime + LobbyDuration;
            }

            if (!notify)
                return;

            RaiseNetworkEvent(new TickerLobbyCountdownEvent(_roundStartTime, Paused));
            SendStatusToAll();
            UpdateInfoText();
        }

        public void ToggleReadyAll(bool ready)
        {
            var status = ready ? PlayerGameStatus.ReadyToPlay : PlayerGameStatus.NotReadyToPlay;
            foreach (var playerUserId in _playerGameStatuses.Keys)
            {
                _playerGameStatuses[playerUserId] = status;
                if (!_playerManager.TryGetSessionById(playerUserId, out var playerSession))
                    continue;
                // CMU14: administrative readiness also respects the server's admission setting.
                if (ready && !DiscordGate.CanPlay(playerSession))
                    _playerGameStatuses[playerUserId] = PlayerGameStatus.NotReadyToPlay;
                RaiseNetworkEvent(GetStatusMsg(playerSession), playerSession.Channel);
            }
            UpdateInfoText();
        }

        public void ToggleReady(ICommonSession player, bool ready)
        {
            if (ready && !DiscordGate.EnsureCanPlay(player)) return; // CMU14
            if (!_playerGameStatuses.ContainsKey(player.UserId))
                return;

            if (!_userDb.IsLoadComplete(player))
                return;

            if (RunLevel != GameRunLevel.PreRoundLobby)
            {
                return;
            }

            _playerGameStatuses[player.UserId] = ready ? PlayerGameStatus.ReadyToPlay : PlayerGameStatus.NotReadyToPlay;
            RaiseNetworkEvent(GetStatusMsg(player), player.Channel);
            // update server info to reflect new ready count
            UpdateInfoText();
        }

        public bool UserHasJoinedGame(ICommonSession session)
            => UserHasJoinedGame(session.UserId);

        public bool UserHasJoinedGame(NetUserId userId)
            => PlayerGameStatuses.TryGetValue(userId, out var status) && status == PlayerGameStatus.JoinedGame;
    }
}
