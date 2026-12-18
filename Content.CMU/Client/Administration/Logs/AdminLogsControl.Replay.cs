using System.Linq;
using Content.Shared.Administration.Logs;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Administration.UI.Logs;

public sealed partial class AdminLogsControl
{
    private readonly Button _replay = new() { Text = Loc.GetString("cmu-logs-mini") };
    private CMUReplayPanel? _clip;
    private int? _pendingReplay;
    private int _nextReplaySerial;
    private int _pendingSerial;
    private bool _resumeReplay;
    private long? _resumeTime;
    private (long Offset, int Follow, CMUReplayCamera? Camera)? _prefetch;
    private CMUReplayReply? _ready;

    private void Prefetch(long offset, int follow)
    {
        if (_clip != null)
            BufferReplay(offset, follow, _clip.Camera, _clip.EntryTime(offset));
    }

    private void PrefetchPan(long offset, int follow, CMUReplayCamera camera)
    {
        if (_clip != null)
            BufferReplay(offset, follow, camera, _clip.AbsoluteMillis);
    }

    private void BufferReplay(long offset, int follow, CMUReplayCamera? camera, long at)
    {
        if (_clip == null || _pendingReplay != null && _prefetch == null)
            return;
        _ready = null;
        _prefetch = (offset, follow, camera);
        SendReplay(offset, follow, at, camera);
    }

    private void CancelReplayRequest()
    {
        _pendingReplay = null;
        _ready = null;
        _prefetch = null;
    }

    internal void RequestReplay()
    {
        if (_replay.Disabled || _sequence.Count == 0 || _showingRound is not { } round ||
            _sequence[_index].Points is not { Length: > 0 })
            return;

        SetPlaying(false);
        FetchReplay(0, true, null, 0);
    }

    private void FetchReplay(long offset, bool resume, long? at, int follow)
    {
        _resumeReplay = resume;
        _resumeTime = at;
        var reuse = _prefetch == (offset, follow, _clip?.Camera);
        _prefetch = null;
        var ready = _ready;
        _ready = null;
        if (reuse)
        {
            if (ready != null)
                CMUReceiveReplay(ready);
            return;
        }
        SendReplay(offset, follow, at, _clip?.Camera);
    }

    private void SendReplay(long offset, int follow, long? at, CMUReplayCamera? camera)
    {
        if (_showingRound is not { } round || _sequence.Count == 0)
            return;
        _pendingReplay = _sequence[_index].Id;
        _pendingSerial = _nextReplaySerial++;
        _replay.Disabled = true;
        _replay.Text = Loc.GetString("cmu-logs-buffer");
        CMURequestReplay?.Invoke(new CMUReplayRequest(round, _pendingReplay.Value, offset, _pendingSerial, follow, camera, at));
    }

    internal void CMUReceiveReplay(CMUReplayReply reply)
    {
        if (_pendingReplay != reply.Id || reply.Serial != _pendingSerial || _showingRound != reply.Round ||
            _sequence.Count == 0 || _sequence[_index].Id != reply.Id)
            return;
        if (_prefetch != null)
        {
            _ready = reply;
            return;
        }
        _pendingReplay = null;
        if (reply.Replay.Failed || reply.Replay.Cues.Length == 0 && reply.Replay.Window == null)
        {
            _clip?.LoadFailed();
            _replay.Disabled = false;
            _replay.Text = Loc.GetString("cmu-logs-retry");
            return;
        }
        _menu?.Close();
        var previous = _clip;
        _clip = new CMUReplayPanel(_sequence[_index], _map.Scene, reply.Replay, CloseClip,
            previous?.Settings, _resumeTime, _resumeReplay, previous);
        previous?.Release();
        previous?.Orphan();
        _clip.PageRequested += FetchReplay;
        _clip.PrefetchRequested += Prefetch;
        _clip.PanPrefetchRequested += PrefetchPan;
        _clip.CancelRequested += CancelReplayRequest;
        CMUReplayHost.AddChild(_clip);
        CMUReplayHost.Visible = true;
        CMUBrowser.Visible = false;
    }

    internal void CloseClip()
    {
        CancelReplayRequest();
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
