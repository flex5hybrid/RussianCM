using System.IO;
using System.Linq;
using Content.Client.Administration.UI.CustomControls;
using Content.Client.Eui;
using Content.Shared.Administration.Logs;
using Content.Shared.Eui;
using JetBrains.Annotations;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using static Content.Shared.Administration.Logs.AdminLogsEuiMsg;

namespace Content.Client.Administration.UI.Logs;

[UsedImplicitly]
public sealed partial class AdminLogsEui : BaseEui
{
    [Dependency] private IClyde _clyde = default!;
    [Dependency] private IUserInterfaceManager _uiManager = default!;
    [Dependency] private IFileDialogManager _dialogManager = default!;
    [Dependency] private ILogManager _log = default!;

    private const char CsvSeparator = ',';
    private const string CsvQuote = "\"";
    private const string CsvHeader = "Date,ID,PlayerID,Severity,Type,Message";

    private ISawmill _sawmill;

    private bool _currentlyExportingLogs = false;

    public AdminLogsEui()
    {
        LogsWindow = new AdminLogsWindow();
        LogsWindow.OnClose += OnCloseWindow;
        LogsControl = LogsWindow.Logs;
        // CMU14: time navigation, player tabs and staff-only follow.
        LogsControl.CMURequest += RequestLogs;
        LogsControl.CMUFollow += request => SendMessage(request);
        LogsControl.CMURequestReplay += request => SendMessage(request);
        LogsControl.CMURequestScene += request => SendMessage(request);
        LogsControl.CMUPlayerChanged += CMUOnPlayersSelected;

        LogsControl.LogSearch.OnTextEntered += _ => RequestLogs();
        LogsControl.RefreshButton.OnPressed += _ => RequestLogs();
        LogsControl.NextButton.OnPressed += _ => NextLogs();
        LogsControl.PopOutButton.OnPressed += _ => PopOut();
        LogsControl.ExportLogs.OnPressed += _ => ExportLogs();

        _sawmill = _log.GetSawmill("admin.logs.ui");
    }

    private WindowRoot? Root { get; set; }

    private IClydeWindow? ClydeWindow { get; set; }

    private AdminLogsWindow? LogsWindow { get; set; }

    private AdminLogsControl LogsControl { get; }

    private bool FirstState { get; set; } = true;

    private void OnRequestClosed(WindowRequestClosedEventArgs args)
    {
        SendMessage(new CloseEuiMessage());
    }

    private void OnCloseWindow()
    {
        if (ClydeWindow == null)
            SendMessage(new CloseEuiMessage());
    }

    private void RequestLogs()
    {
        LogsControl.NextButton.Disabled = true; // CMU14
        var request = new LogsRequest(
            LogsControl.SelectedRoundId,
            LogsControl.Search,
            LogsControl.SelectedTypes.ToHashSet(),
            // CMU14: null, null, null, LogsControl.SelectedPlayers.Count != 0, LogsControl.SelectedPlayers.ToArray(),
            LogsControl.SelectedImpacts.ToHashSet(),
            LogsControl.CMUBefore,
            LogsControl.CMUAfter,
            LogsControl.CMUAllPlayers || LogsControl.SelectedPlayers.Count != 0,
            LogsControl.CMUAllPlayers ? null : LogsControl.SelectedPlayers.ToArray(),
            null,
            LogsControl.IncludeNonPlayerLogs,
            // CMU14: DateOrder.Descending);
            LogsControl.CMUOrder);

        SendMessage(request);
    }

    private void NextLogs()
    {
        LogsControl.NextButton.Disabled = true;
        var request = new NextLogsRequest();
        SendMessage(request);
    }

    private async void ExportLogs()
    {
        if (_currentlyExportingLogs)
            return;

        _currentlyExportingLogs = true;
        LogsControl.ExportLogs.Disabled = true;

        var file = await _dialogManager.SaveFile(new FileDialogFilters(new FileDialogFilters.Group("csv")));

        if (file == null)
            return;

        try
        {
            // Buffer is set to 4KB for performance reasons. As the average export of 1000 logs is ~200KB
            await using var writer = new StreamWriter(file.Value.fileStream, bufferSize: 4096);
            await writer.WriteLineAsync(CsvHeader);
            foreach (var child in LogsControl.LogsContainer.Children)
            {
                if (child is not AdminLogLabel logLabel || !child.Visible)
                    continue;

                var log = logLabel.Log;

                // Date
                // I swear to god if someone adds ,s or "s to the other fields...
                await writer.WriteAsync(log.Date.ToString("s", System.Globalization.CultureInfo.InvariantCulture));
                await writer.WriteAsync(CsvSeparator);
                // ID
                await writer.WriteAsync(log.Id.ToString());
                await writer.WriteAsync(CsvSeparator);
                // PlayerID
                var players = log.Players;
                for (var i = 0; i < players.Length; i++)
                {
                    await writer.WriteAsync(players[i] + (i == players.Length - 1 ? "" : " "));
                }
                await writer.WriteAsync(CsvSeparator);
                // Severity
                await writer.WriteAsync(log.Impact.ToString());
                await writer.WriteAsync(CsvSeparator);
                // Type
                await writer.WriteAsync(log.Type.ToString());
                await writer.WriteAsync(CsvSeparator);
                // Message
                await writer.WriteAsync(CsvQuote);
                await writer.WriteAsync(log.Message.Replace(CsvQuote, CsvQuote + CsvQuote));
                await writer.WriteAsync(CsvQuote);

                await writer.WriteLineAsync();
            }
        }
        catch (Exception exc)
        {
            _sawmill.Error($"Error when exporting admin log:\n{exc.StackTrace}");
        }
        finally
        {
            await file.Value.fileStream.DisposeAsync();
            _currentlyExportingLogs = false;
            LogsControl.ExportLogs.Disabled = false;
        }
    }

    private void PopOut()
    {
        if (LogsWindow == null)
        {
            return;
        }

        var monitor = _clyde.EnumerateMonitors().First();

        ClydeWindow = _clyde.CreateWindow(new WindowCreateParameters
        {
            Maximized = false,
            Title = Loc.GetString("admin-logs-title"),
            Monitor = monitor,
            Width = 1100,
            // CMU14: Height = 400
            Height = 650
        });

        LogsControl.Orphan();
        LogsWindow.Close();
        LogsWindow = null;

        ClydeWindow.RequestClosed += OnRequestClosed;
        ClydeWindow.DisposeOnClose = true;

        Root = _uiManager.CreateWindowRoot(ClydeWindow);
        Root.AddChild(LogsControl);

        LogsControl.PopOutButton.Disabled = true;
        LogsControl.PopOutButton.Visible = false;
        CMUApplyTitle(); // CMU14: per-player log window title
    }

    public override void HandleState(EuiStateBase state)
    {
        var s = (AdminLogsEuiState) state;

        if (s.IsLoading)
        {
            return;
        }

        LogsControl.CMURoundStart = s.CMURoundStart; // CMU14
        LogsControl.SetCurrentRound(s.RoundId);
        // CMU14: LogsControl.SetPlayers(s.Players);
        LogsControl.SetPlayers(new(s.Players));
        CMUOnPlayerNames(s.Players); // CMU14: per-player log window title
        LogsControl.UpdateCount(round: s.RoundLogs);

        if (!FirstState)
        {
            return;
        }

        FirstState = false;
        LogsControl.SetRoundSpinBox(s.RoundId);
        RequestLogs();
    }

    public override void HandleMessage(EuiMessageBase msg)
    {
        base.HandleMessage(msg);

        switch (msg)
        {
            case CMUReplayReply replay: // CMU14: the server chooses the time, location and related events.
                LogsControl.CMUReceiveReplay(replay);
                break;
            case CMUSceneReply scene: // CMU14: details for the currently selected entry only.
                LogsControl.CMUReceiveScene(scene);
                break;
            case NewLogs newLogs:
                if (newLogs.Replace)
                {
                    LogsControl.SetLogs(newLogs.Logs);
                }
                else
                {
                    LogsControl.AddLogs(newLogs.Logs);
                }

                LogsControl.NextButton.Disabled = !newLogs.HasNext;
                break;

            case SetLogFilter setLogFilter:
                if (setLogFilter.Search != null)
                { // CMU14: include low-level search hits.
                    LogsControl.CMUShowAllLevels();
                    LogsControl.LogSearch.SetText(setLogFilter.Search);
                }

                if (setLogFilter.Players != null)
                {
                    LogsControl.SelectPlayers(setLogFilter.Players);
                    LogsControl.CMUSeedTabs(setLogFilter.Players); // CMU14
                    CMUOnPlayersSelected(setLogFilter.Players); // CMU14: per-player log window title
                }

                if (setLogFilter.Types != null)
                { // CMU14
                    LogsControl.CMUShowAllLevels();
                    LogsControl.SetTypesSelection(setLogFilter.Types, setLogFilter.InvertTypes);
                }

                // CMU14: a preselection can also arrive after the first page.
                if (!FirstState)
                    RequestLogs();
                break;
        }
    }

    public override void Opened()
    {
        base.Opened();

        // LogsWindow?.OpenCentered(); // CMU14
        CMUOpenCascaded(); // CMU14: cascade log windows instead of stacking them
    }

    public override void Closed()
    {
        base.Closed();
        CMUOnClosed(); // CMU14: cascade log windows
        LogsControl.CMUReplacingLogs(); // CMU14: dismiss any popup on the modal root.

        if (ClydeWindow != null)
        {
            ClydeWindow.RequestClosed -= OnRequestClosed;
        }

        LogsControl.Orphan();
        LogsWindow?.Close();
        Root?.Orphan();
        ClydeWindow?.Dispose();
    }
}
