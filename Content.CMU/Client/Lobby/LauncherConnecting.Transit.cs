using Content.Client.CMU14.Lobby;
using Robust.Shared.Network;

namespace Content.Client.Launcher;

public sealed partial class LauncherConnecting
{
    internal void CancelConnection()
    {
        if (CurrentPage != Page.Connecting || !CmuTransitConsole.CanCancel(ConnectionState))
            return;

        _baseClient.DisconnectFromServer(Loc.GetString("cmu-transit-cancelled"));
        CurrentPage = Page.Cancelled;
    }
}

public sealed partial class LauncherConnectingGui
{
    internal void DetachTransit()
    {
        _state.PageChanged -= OnPageChanged;
        _state.ConnectFailReasonChanged -= ConnectFailReasonChanged;
        _state.ConnectionStateChanged -= ConnectionStateChanged;
        _state.ConnectFailed -= HandleDisconnectReason;
        IoCManager.Resolve<ExtendedDisconnectInformationManager>().LastNetDisconnectedArgsChanged -=
            LastNetDisconnectedArgsChanged;
    }

    internal static string DisplayAddress(string address)
    {
        // The launcher can pass a URI. Only the endpoint belongs on the display.
        var uri = address.Contains("://", StringComparison.Ordinal) ? address : "ss14://" + address;
        try
        {
            return new Uri(uri).Authority;
        }
        // The content sandbox exposes Uri but not UriKind or UriFormatException.
        // An invalid endpoint has no safe display fallback.
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private void RefreshTransit(ClientConnectionState state)
    {
        var failed = _state.CurrentPage is LauncherConnecting.Page.ConnectFailed or LauncherConnecting.Page.Disconnected;
        CancelConnect.Visible = ConnectingStatus.Visible && CmuTransitConsole.CanCancel(state);
        Meter.Failed = failed;
        Meter.State = state;
        Transit.Report(state, failed);
    }
}
