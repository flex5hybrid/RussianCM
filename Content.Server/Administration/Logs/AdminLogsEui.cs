using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Server.GameTicking;
using Content.Shared.Administration;
using Content.Shared.Administration.Logs;
using Content.Shared.CCVar;
using Content.Shared.Database;
using Content.Shared.Eui;
using Microsoft.Extensions.ObjectPool;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;
using Robust.Shared.Utility;
using static Content.Shared.Administration.Logs.AdminLogsEuiMsg;

namespace Content.Server.Administration.Logs;

public sealed partial class AdminLogsEui : BaseEui
{
    [Dependency] private IAdminLogManager _adminLogs = default!;
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private ILogManager _logManager = default!;
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private IEntityManager _e = default!;

    private readonly ISawmill _sawmill;

    private int _clientBatchSize;
    private bool _isLoading = true;
    private readonly Dictionary<Guid, string> _players = new();
    private int _roundLogs;
    private CancellationTokenSource _logSendCancellation = new();
    private LogFilter _filter;

    private readonly DefaultObjectPool<List<SharedAdminLog>> _adminLogListPool =
        new(new ListPolicy<SharedAdminLog>());

    public AdminLogsEui()
    {
        IoCManager.InjectDependencies(this);

        _sawmill = _logManager.GetSawmill(AdminLogManager.SawmillId);

        _configuration.OnValueChanged(CCVars.AdminLogsClientBatchSize, ClientBatchSizeChanged, true);

        _filter = new LogFilter
        {
            CancellationToken = _logSendCancellation.Token,
            Limit = _clientBatchSize
        };
    }

    private int CurrentRoundId => _e.System<GameTicker>().RoundId;

    public override async void Opened()
    {
        base.Opened();

        _adminManager.OnPermsChanged += OnPermsChanged;

        var roundId = _filter.Round ?? CurrentRoundId;
        await LoadFromDb(roundId);
    }

    private void ClientBatchSizeChanged(int value)
    {
        _clientBatchSize = value;
    }

    private void OnPermsChanged(AdminPermsChangedEventArgs args)
    {
        if (args.Player == Player && !_adminManager.HasAdminFlag(Player, AdminFlags.Logs))
        {
            Close();
        }
    }

    public override EuiStateBase GetNewState()
    {
        if (_isLoading)
        {
            return new AdminLogsEuiState(CurrentRoundId, new Dictionary<Guid, string>(), 0)
            {
                IsLoading = true
            };
        }

        // CMU14: var state = new AdminLogsEuiState(CurrentRoundId, _players, _roundLogs);
        var state = new AdminLogsEuiState(CurrentRoundId, _players, _roundLogs) { CMURoundStart = _cmuRoundStart };

        return state;
    }

    public override async void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        if (!_adminManager.HasAdminFlag(Player, AdminFlags.Logs))
        {
            return;
        }

        switch (msg)
        {
            // CMU14: only follow a participant chosen by the server.
            case CMUSceneRequest scene:
                await CMUSendScene(scene);
                break;
            case CMUReplayRequest replay:
                await CMUSendReplay(replay);
                break;
            case CMUFollowFightRequest follow:
                CMUFollowFight(follow);
                break;
            case LogsRequest request:
            {
                _sawmill.Info($"Admin log request from admin with id {Player.UserId.UserId} and name {Player.Name}");

                _cmuSent.Clear(); // CMU14: scenes are restricted to results in this search.
                _logSendCancellation.Cancel();
                _logSendCancellation.Dispose(); // CMU14
                _logSendCancellation = new CancellationTokenSource();
                _filter = new LogFilter
                {
                    CancellationToken = _logSendCancellation.Token,
                    Round = request.RoundId,
                    Search = request.Search,
                    Types = request.Types,
                    Impacts = request.Impacts,
                    DateOrder = request.DateOrder == DateOrder.Ascending ? DateOrder.Ascending : DateOrder.Descending, // CMU14
                    Before = request.Before,
                    After = request.After,
                    IncludePlayers = request.IncludePlayers,
                    AnyPlayers = request.AnyPlayers,
                    AllPlayers = request.AllPlayers,
                    IncludeNonPlayers = request.IncludeNonPlayers,
                    CMURequirePlayer = request.IncludePlayers && !request.IncludeNonPlayers, // CMU14
                    LastLogId = null,
                    Limit = _clientBatchSize
                };

                var roundId = _filter.Round ??= CurrentRoundId;
                // CMU14: reject stale results when switching tabs or time ranges.
                // await LoadFromDb(roundId);
                // SendLogs(true, _filter);
                var current = _filter;
                if (roundId != _cmuLoadedRound || _isLoading || DateTime.UtcNow >= _cmuRefreshPlayers)
                    await LoadFromDb(roundId);
                if (current == _filter && !current.CancellationToken.IsCancellationRequested)
                    SendLogs(true, current);
                break;
            }
            case NextLogsRequest:
            {
                _sawmill.Info($"Admin log next batch request from admin with id {Player.UserId.UserId} and name {Player.Name}");

                // CMU14: SendLogs(false, _filter);
                if (!_isLoading && _filter.LastLogId != null)
                    SendLogs(false, _filter);
                break;
            }
        }
    }

    public void SetLogFilter(string? search = null, List<Guid>? players = null, bool invertTypes = false, HashSet<LogType>? types = null)
    {
        var message = new SetLogFilter(
            search,
            players,
            invertTypes,
            types);

        SendMessage(message);
    }

    private async void SendLogs(bool replace, LogFilter filter)
    {
        var stopwatch = new Stopwatch();
        stopwatch.Start();

        // CMU14: a jump can supersede an in-flight page. Cancellation is normal here.
        // var logs = await Task.Run(async () => await _adminLogs.All(filter, _adminLogListPool.Get),
        //     filter.CancellationToken);
        if (_cmuSending == filter)
            return;
        _cmuSending = filter;
        List<SharedAdminLog> logs;
        try
        {
            logs = await Task.Run(() => _adminLogs.All(filter, _adminLogListPool.Get), filter.CancellationToken);
        }
        catch (OperationCanceledException) when (filter.CancellationToken.IsCancellationRequested)
        {
            return;
        }
        finally
        {
            if (_cmuSending == filter)
                _cmuSending = null;
        }

        if (logs.Count > 0)
        {
            filter.LogsSent += logs.Count;

            var largestId = filter.DateOrder switch
            {
                // CMU14: DateOrder.Ascending => 0,
                DateOrder.Ascending => ^1,
                DateOrder.Descending => ^1,
                _ => throw new ArgumentOutOfRangeException(nameof(filter.DateOrder), filter.DateOrder, null)
            };

            filter.LastLogId = logs[largestId].Id;
        }

        var message = new NewLogs(logs, replace, logs.Count >= filter.Limit);

        if (filter.CancellationToken.IsCancellationRequested)
        { // CMU14: release superseded pages too.
            _adminLogListPool.Return(logs);
            return;
        } // CMU14

        // CMU14: only allow a detail request for an event already sent to this viewer.
        foreach (var log in logs)
            _cmuSent[log.Id] = log;
        SendMessage(message);

        _sawmill.Info($"Sent {logs.Count} logs to {Player.Name} in {stopwatch.Elapsed.TotalMilliseconds} ms");

        _adminLogListPool.Return(logs);
    }

    public override void Closed()
    {
        base.Closed();

        _configuration.UnsubValueChanged(CCVars.AdminLogsClientBatchSize, ClientBatchSizeChanged);
        _adminManager.OnPermsChanged -= OnPermsChanged;

        _cmuLoad++; // CMU14: discard pending round loads.
        _logSendCancellation.Cancel();
        _logSendCancellation.Dispose();
    }

    private async Task LoadFromDb(int roundId)
    {
        _isLoading = true;
        StateDirty();

        var cmuLoad = ++_cmuLoad; // CMU14
        var round = _adminLogs.Round(roundId);
        var count = _adminLogs.CountLogs(roundId);
        await Task.WhenAll(round, count);

        // CMU14: a newer selection supersedes this list.
        if (cmuLoad != _cmuLoad)
            return;
        _cmuRoundStart = (await round).StartDate;
        _cmuLoadedRound = roundId;
        _cmuRefreshPlayers = DateTime.UtcNow.AddSeconds(10);

        var players = (await round).Players
            .ToDictionary(player => player.UserId, player => player.LastSeenUserName);

        _players.Clear();

        foreach (var (id, name) in players)
        {
            _players.Add(id, name);
        }

        _roundLogs = await count;

        _isLoading = false;
        StateDirty();
    }
}
