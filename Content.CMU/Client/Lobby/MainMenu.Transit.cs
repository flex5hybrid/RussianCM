using Content.Client.CMU14.Lobby;
using Robust.Client.UserInterface;
using Robust.Shared.Network;

namespace Content.Client.MainMenu
{
    public sealed partial class MainScreen
    {
        private void CancelConnection()
        {
            if (!_isConnecting || !CmuTransitConsole.CanCancel(_netManager.ClientConnectState))
                return;

            _client.DisconnectFromServer(Loc.GetString("cmu-transit-cancelled"));
            _setConnectingState(false);
            _mainMenuControl.ShowCancelled();
        }
    }
}

namespace Content.Client.MainMenu.UI
{
    public sealed partial class MainMenuControl
    {
        private string _failure = string.Empty;

        private void InitializeTransit()
        {
            CopyReason.OnPressed += _ =>
            {
                if (_failure.Length > 0)
                    IoCManager.Resolve<IClipboardManager>().SetText(_failure);
            };
            LinkChanged(ClientConnectionState.NotConnecting);
        }

        internal void ShowConnecting(bool connecting)
        {
            if (connecting)
            {
                Failure.Visible = CopyReason.Visible = false;
                _failure = string.Empty;
                Meter.Failed = false;
            }
            else
            {
                DirectConnectButton.Visible = true;
                CancelConnect.Visible = false;
            }
        }

        internal void LinkChanged(ClientConnectionState state)
        {
            Transit.Report(state, Meter.Failed);
            Meter.State = state;
            CancelConnect.Visible = CmuTransitConsole.CanCancel(state);
            DirectConnectButton.Visible = !CancelConnect.Visible;
            ConnectStatus.Visible = state != ClientConnectionState.NotConnecting;
            ConnectStatus.Text = Loc.GetString($"connecting-state-{state}");
        }

        internal void ShowFailure(string reason)
        {
            Meter.Failed = true;
            LinkChanged(ClientConnectionState.NotConnecting);
            _failure = Loc.GetString("main-menu-failed-to-connect", ("reason", reason));
            Reason.SetMessage(_failure);
            Failure.Visible = CopyReason.Visible = true;
        }

        internal void ShowCancelled()
        {
            LinkChanged(ClientConnectionState.NotConnecting);
            ConnectStatus.Text = Loc.GetString("cmu-transit-cancelled");
            ConnectStatus.Visible = true;
        }
    }
}
