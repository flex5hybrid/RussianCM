using System.Linq;
using System.Numerics;
using Content.Client.CMU14.Lobby;
using Content.Client.Stylesheets;
using Content.Client.UserInterface.Controls;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;
using Robust.Shared.Maths;
using Robust.Shared.Timing;

namespace Content.Client.CMU14.Interface.Hud;

/// <summary>Operate on the actual open windows. No BUI is opened, cloned, closed or resized here.</summary>
internal sealed class CmuWindowSwitch : ContainerButton
{
    private readonly Label _count;
    private Popup? _list;
    private bool _dirty;
    private Control Host => UserInterfaceManager.WindowRoot;
    internal Popup? List => _list;
    internal enum Dock { Keep, Left, Center, Right }

    public CmuWindowSwitch()
    {
        Name = "CmuWindowSwitch";
        SetWidth = 101;
        SetHeight = 22;
        VerticalAlignment = VAlignment.Center;
        ToolTip = Loc.GetString("cmu-deck-switch-hint");
        _count = new Label
        {
            HorizontalExpand = true, ClipText = true, Align = Label.AlignMode.Center,
            VAlign = Label.VAlignMode.Center, StyleClasses = { "CmuLobbyCode" },
            MouseFilter = MouseFilterMode.Ignore,
        };
        AddChild(_count);
        OnPressed += _ => ShowList();
    }

    protected override void DrawModeChanged()
    {
        base.DrawModeChanged();
        StyleBoxOverride = CmuHudStyle.Box(DrawMode == DrawModeEnum.Hover ? CmuHudTone.Hover : CmuHudTone.Inset);
    }

    protected override void EnteredTree()
    {
        base.EnteredTree();
        Host.OnChildAdded += Changed;
        Host.OnChildRemoved += Changed;
        _dirty = true;
    }

    protected override void ExitedTree()
    {
        Host.OnChildAdded -= Changed;
        Host.OnChildRemoved -= Changed;
        _list?.Close();
        base.ExitedTree();
    }

    protected override void VisibilityChanged(bool newVisible)
    {
        base.VisibilityChanged(newVisible);
        if (!newVisible)
            _list?.Close();
        _dirty = true;
    }

    private void Changed(Control child)
    {
        if (child is BaseWindow)
            _dirty = true;
    }

    private IEnumerable<BaseWindow> Windows()
    {
        for (var i = Host.ChildCount - 1; i >= 0; i--)
            if (Host.GetChild(i) is BaseWindow { VisibleInTree: true } window && window is not RadialMenu)
                yield return window;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!_dirty)
            return;

        _list?.Close();
        UpdateCount(Windows().Count());
    }

    private void UpdateCount(int count)
    {
        _dirty = false;
        _count.Text = Loc.GetString("cmu-deck-count", ("count", count.ToString("00")));
        Disabled = count == 0;
        _count.FontColorOverride = Disabled ? CrtTerminalPalette.TextDim : CrtTerminalPalette.TextBright;
    }

    internal void ShowList()
    {
        if (!VisibleInTree || !StyleNano.CrtUiEnabled || _list != null)
            return;
        var windows = Windows().ToArray();
        UpdateCount(windows.Length);
        if (windows.Length == 0)
            return;

        var root = UserInterfaceManager.ModalRoot;
        var width = MathF.Min(448, root.Width - 12);
        if (width < 150 || root.Height < 84)
            return;
        var popup = _list = new Popup { Name = "CmuWindowMenu" };
        var panel = new CmuHudPanel { PanelOverride = CmuHudStyle.Box(padding: 5) };
        var scroll = new ScrollContainer { HScrollEnabled = false, VerticalExpand = true };
        var rows = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 3, HorizontalExpand = true,
        };
        var copies = new Dictionary<string, int>();
        foreach (var window in windows)
        {
            var unit = CmuInstrument.For(window);
            var title = window switch
            {
                DefaultWindow standard => standard.Title,
                FancyWindow fancy => fancy.Title,
                _ => unit.Caption is { } key ? Loc.GetString(key) : null,
            };
            if (string.IsNullOrWhiteSpace(title))
                title = Loc.GetString("cmu-deck-instrument", ("code", unit.Code), ("number", rows.ChildCount + 1));
            var count = copies[title] = copies.GetValueOrDefault(title) + 1;
            if (count > 1)
                title = $"{title} [{count}]";
            var row = new BoxContainer { HorizontalExpand = true, SeparationOverride = 3 };
            var show = new ContainerButton
            {
                MinHeight = 36, HorizontalExpand = true, ToolTip = title,
                StyleClasses = { StyleNano.StyleClassCrtCommandCell },
            };
            var face = new BoxContainer { SeparationOverride = 6, MouseFilter = MouseFilterMode.Ignore };
            face.AddChild(new CmuOsIcon { Symbol = unit.Symbol, MinSize = new Vector2(18), SetWidth = 18 });
            if (width >= 380)
                face.AddChild(new Label
                {
                    Text = unit.Code, VAlign = Label.VAlignMode.Center,
                    StyleClasses = { "CmuLobbyCode" }, MouseFilter = MouseFilterMode.Ignore,
                });
            face.AddChild(new Label
            {
                Text = title, ClipText = true, HorizontalExpand = true, VAlign = Label.VAlignMode.Center,
                StyleClasses = { "CmuLobbyStrong" }, MouseFilter = MouseFilterMode.Ignore,
            });
            show.AddChild(face);
            show.OnPressed += _ => Select(window, Dock.Keep);
            row.AddChild(show);
            // Unusual surfaces own their own coordinate systems. Only raise those.
            if (window is DefaultWindow or FancyWindow)
            {
                if (width >= 310)
                    PositionButton(Dock.Left, "<", "cmu-deck-left");
                PositionButton(Dock.Center, "[]", "cmu-deck-center");
                if (width >= 310)
                    PositionButton(Dock.Right, ">", "cmu-deck-right");
            }
            rows.AddChild(row);

            void PositionButton(Dock dock, string text, string hint)
            {
                var key = new Button
                {
                    Text = text, ToolTip = Loc.GetString(hint), SetWidth = 36,
                    StyleClasses = { StyleNano.StyleClassCrtCommandCell },
                };
                key.OnPressed += _ => Select(window, dock);
                row.AddChild(key);
            }
        }

        scroll.AddChild(rows);
        panel.AddChild(scroll);
        popup.AddChild(panel);
        popup.OnPopupHide += () =>
        {
            _list = null;
            popup.Orphan();
        };
        root.AddChild(popup);
        var size = new Vector2(width, MathF.Min(MathF.Min(400, root.Height - 12), windows.Length * 39 + 12));
        var pos = GlobalPosition + new Vector2(Width - size.X, Height + 4);
        if (pos.Y + size.Y > root.Height)
            pos.Y = GlobalPosition.Y - size.Y - 4;
        popup.Open(UIBox2.FromDimensions(Vector2.Clamp(pos, Vector2.Zero, Vector2.Max(root.Size - size, Vector2.Zero)), size));
    }

    internal void Select(BaseWindow window, Dock dock)
    {
        _list?.Close();
        if (!VisibleInTree || window.Parent != Host || !window.VisibleInTree || window is RadialMenu)
            return;

        if (dock != Dock.Keep && window is (DefaultWindow or FancyWindow))
        {
            var room = Vector2.Max(Host.Size - window.Size, Vector2.Zero);
            var x = dock switch
            {
                Dock.Left => MathF.Min(8, room.X / 2),
                Dock.Right => MathF.Max(room.X - 8, room.X / 2),
                _ => room.X / 2,
            };
            var y = dock == Dock.Center ? room.Y / 2 : Math.Clamp(window.Position.Y, 0, room.Y);
            LayoutContainer.SetPosition(window, new Vector2(MathF.Floor(x), MathF.Floor(y)));
        }
        window.MoveToFront();
    }
}
