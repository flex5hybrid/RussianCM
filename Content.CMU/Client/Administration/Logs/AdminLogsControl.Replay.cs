using System.Linq;
using Content.Shared.Administration.Logs;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Administration.UI.Logs;

public sealed partial class AdminLogsControl
{
    private readonly Button _replay = new() { Text = Loc.GetString("cmu-logs-mini") };
    private CMUReplayPanel? _clip;
    private int? _pendingReplay;

    internal void RequestReplay()
    {
        if (_replay.Disabled || _sequence.Count == 0 || _showingRound is not { } round ||
            _sequence[_index].Points is not { Length: > 0 })
            return;

        SetPlaying(false);
        _pendingReplay = _sequence[_index].Id;
        _replay.Disabled = true;
        _replay.Text = Loc.GetString("cmu-logs-buffer");
        CMURequestReplay?.Invoke(new CMUReplayRequest(round, _pendingReplay.Value));
    }

    internal void CMUReceiveReplay(CMUReplayReply reply)
    {
        if (_pendingReplay != reply.Id || _showingRound != reply.Round || _sequence.Count == 0 ||
            _sequence[_index].Id != reply.Id || reply.Replay.Cues.Length == 0)
            return;
        _pendingReplay = null;
        _menu?.Close();
        _clip = new CMUReplayPanel(_sequence[_index], _map.Scene, reply.Replay, CloseClip);
        CMUReplayHost.AddChild(_clip);
        CMUReplayHost.Visible = true;
        CMUBrowser.Visible = false;
    }

    internal void CloseClip()
    {
        _pendingReplay = null;
        _replay.Disabled = false;
        _replay.Text = Loc.GetString("cmu-logs-mini");
        if (_clip == null)
            return;
        _clip.Release();
        _clip.Orphan();
        _clip = null;
        CMUReplayHost.Visible = false;
        CMUBrowser.Visible = true;
    }

    private void UpdateFollow()
    {
        CMUFollowButton.Disabled = CurrentRound == 0 || CurrentRound != SelectedRoundId;
        CMUFollowButton.Text = Loc.GetString(_sequence.Count > 0 && _sequence[_index].Players.Length > 0
            ? "cmu-logs-live" : "cmu-logs-follow");
    }

    internal void FollowLive()
    {
        if (CMUFollowButton.Disabled)
            return;
        if (_sequence.Count == 0 || _sequence[_index].Players.Length == 0)
        {
            CMUFollow?.Invoke(new CMUFollowFightRequest());
            return;
        }

        var log = _sequence[_index];
        var round = SelectedRoundId;
        var people = log.Players.Distinct().ToArray();
        void Follow(Guid id) => CMUFollow?.Invoke(new CMUFollowFightRequest(round, log.Id, id));
        if (people.Length == 1)
        {
            Follow(people[0]);
            return;
        }

        _menu?.Close();
        var list = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
        var popup = _menu = new Popup { Children = { new PanelContainer { Children = { list } } } };
        foreach (var person in people)
        {
            var name = _names.GetValueOrDefault(person, Loc.GetString("cmu-logs-player"));
            var button = new Button { Text = name };
            button.OnPressed += _ =>
            {
                popup.Close();
                Follow(person);
            };
            list.AddChild(button);
        }
        UserInterfaceManager.ModalRoot.AddChild(popup);
        popup.OnPopupHide += () => popup.Orphan();
        popup.OpenAtMouse();
    }
}
