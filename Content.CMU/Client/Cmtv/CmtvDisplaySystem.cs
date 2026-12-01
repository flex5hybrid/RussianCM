using Content.Client.Viewport;
using Content.Client.UserInterface.Systems.Chat;
using Content.Shared.Chat;
using Robust.Shared.Utility;
using Content.Shared.CMU14.Cmtv;
using Content.Shared.GameTicking;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.Client.CMU14.Cmtv;

public sealed partial class CmtvDisplaySystem : EntitySystem
{
    [Dependency] private IUserInterfaceManager _ui = default!;
    [Dependency] private IEyeManager _eyes = default!;
    [Dependency] private IPlayerManager _players = default!;

    private Control? _display;
    private ScalingViewport? _viewport;
    private Label? _title, _captions;
    private readonly Queue<string> _lines = new();
    private NetEntity _owner;
    private bool _wasAttached;

    public override void Initialize()
    {
        _ui.GetUIController<ChatUIController>().MessageAdded += OnChat;
        SubscribeNetworkEvent<CmtvDisplayEvent>(OnDisplay);
        SubscribeNetworkEvent<CmtvClearCaptionsEvent>(_ => ClearCaptions());
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(_ => Clear());
    }

    private void OnDisplay(CmtvDisplayEvent ev)
    {
        if (ev.Mode == CmtvDisplay.Off && ev.Owner != _owner)
            return;
        var broadcast = ev.Mode is CmtvDisplay.Standby or CmtvDisplay.Broadcast;
        if (broadcast && _viewport != null && ev.Owner == _owner)
        {
            UpdateShot(ev);
            return;
        }
        Clear();
        _owner = ev.Owner;
        if (ev.Mode == CmtvDisplay.Off)
            return;
        if (ev.Mode is CmtvDisplay.Offered or CmtvDisplay.OnAir)
        {
            var handoff = new Button
            {
                Text = Loc.GetString(ev.Mode == CmtvDisplay.Offered ? "cmu-cmtv-decline" : "cmu-cmtv-handoff"),
                ToolTip = ev.Caption,
            };
            handoff.OnPressed += _ => RaiseNetworkEvent(new CmtvHandoffEvent());
            _ui.PopupRoot.AddChild(handoff);
            LayoutContainer.SetAnchorPreset(handoff, LayoutContainer.LayoutPreset.CenterTop);
            LayoutContainer.SetGrowHorizontal(handoff, LayoutContainer.GrowDirection.Both);
            LayoutContainer.SetMarginTop(handoff, 40);
            _display = handoff;
            return;
        }

        var screen = new Control();
        _ui.PopupRoot.AddChild(screen);
        LayoutContainer.SetAnchorPreset(screen, LayoutContainer.LayoutPreset.Wide);
        screen.AddChild(new PanelContainer { PanelOverride = new StyleBoxFlat { BackgroundColor = Color.Black } });
        _viewport = new ScalingViewport { ViewportSize = new Vector2i(640, 480), RenderZLevels = true, Eye = _eyes.CurrentEye };
        _captions = new Label { VerticalAlignment = Control.VAlignment.Bottom, ClipText = true };
        _title = new Label { HorizontalAlignment = Control.HAlignment.Center };
        screen.AddChild(_viewport);
        screen.AddChild(_captions);
        screen.AddChild(_title);
        _display = screen;
        UpdateShot(ev);
    }

    private void UpdateShot(CmtvDisplayEvent ev)
    {
        ClearCaptions();
        var live = ev.Mode == CmtvDisplay.Broadcast;
        _viewport!.Visible = live;
        _title!.VerticalAlignment = live ? Control.VAlignment.Top : Control.VAlignment.Center;
        _title.Text = live ? Loc.GetString("cmu-cmtv-now-showing", ("name", ev.Caption)) : Loc.GetString("cmu-cmtv-standby");
    }

    public override void FrameUpdate(float frameTime)
    {
        if (_display == null)
            return;
        if (_players.LocalEntity is { } local && GetNetEntity(local) == _owner)
            _wasAttached = true;
        else if (_wasAttached)
            Clear();
        if (_viewport != null)
            _viewport.Eye = _eyes.CurrentEye;
    }

    private void OnChat(ChatMessage message)
    {
        if (_viewport?.Visible != true || _captions == null || message.HideChat || message.Channel is not (ChatChannel.Local or ChatChannel.Emotes))
            return;
        var line = FormattedMessage.RemoveMarkupPermissive(message.WrappedMessage);
        if (_lines.Count == 3)
            _lines.Dequeue();
        _lines.Enqueue(line);
        _captions.Text = string.Join("\n", _lines);
    }

    private void ClearCaptions()
    {
        _lines.Clear();
        if (_captions != null)
            _captions.Text = "";
    }

    private void Clear()
    {
        ClearCaptions();
        _title = _captions = null;
        _display?.Orphan();
        _display = null;
        _viewport = null;
        _wasAttached = false;
    }

    public override void Shutdown()
    {
        Clear();
        _ui.GetUIController<ChatUIController>().MessageAdded -= OnChat;
        base.Shutdown();
    }
}
